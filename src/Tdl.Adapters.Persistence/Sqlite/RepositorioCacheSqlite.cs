using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Tdl.Domain.Config;
using Tdl.Domain.Ports;

namespace Tdl.Adapters.Persistence.Sqlite;

/// <summary>
/// Cache local concorrente em SQLite WAL com compatibilidade SHA-256 legada e PRAGMA user_version = 1.
/// </summary>
public sealed class RepositorioCacheSqlite : ICacheTraducaoPort
{
    public const int SchemaVersion = ConstantesPipeline.SchemaVersionCache;
    public const int TimeoutSegundos = 30;
    public const int ChunkParametros = ConstantesPipeline.ChunkParametrosSqlite;

    private static readonly (string Nome, string Tipo)[] ColunasEsquemaV1 =
    [
        ("src_lang", "TEXT"),
        ("dest_lang", "TEXT"),
        ("texto_traduzido", "TEXT"),
        ("data_criacao", "TIMESTAMP"),
    ];

    private readonly object _lockEscrita = new();
    private readonly string _connectionString;

    public string DbPath { get; }

    public RepositorioCacheSqlite(string? dbPath = null, string? diretorioExecucao = null)
    {
        var baseDir = diretorioExecucao ?? AppContext.BaseDirectory;
        var caminho = !string.IsNullOrWhiteSpace(dbPath)
            ? dbPath
            : Environment.GetEnvironmentVariable("TRADUTOR_CACHE_DB");

        if (string.IsNullOrWhiteSpace(caminho))
            caminho = "cache_traducoes.db";

        DbPath = Path.IsPathRooted(caminho) ? Path.GetFullPath(caminho) : Path.GetFullPath(Path.Combine(baseDir, caminho));
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = TimeoutSegundos,
            Pooling = true,
        }.ToString();

        InicializarBanco();
    }

    public static string GerarHash(string texto, string srcLang, string destLang, string provedor = "google")
    {
        var raw = string.IsNullOrEmpty(provedor) || provedor == "google"
            ? $"{srcLang}_{destLang}_{texto}"
            : $"{provedor}_{srcLang}_{destLang}_{texto}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexStringLower(bytes);
    }

    public SqliteConnection AbrirConexao()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        ExecutarPragma(conn, "PRAGMA busy_timeout=30000;");
        ExecutarPragma(conn, "PRAGMA synchronous=NORMAL;");
        return conn;
    }

    public int ObterVersaoSchema()
    {
        using var conn = AbrirConexao();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        var result = cmd.ExecuteScalar();
        return result is null ? 0 : Convert.ToInt32(result);
    }

    public string? Get(string texto, string srcLang, string destLang, string provedor = "google")
    {
        var hash = GerarHash(texto, srcLang, destLang, provedor);
        using var conn = AbrirConexao();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT texto_traduzido FROM traducoes WHERE hash_origem = $h;";
        cmd.Parameters.AddWithValue("$h", hash);
        var result = cmd.ExecuteScalar();
        return result is string s ? s : null;
    }

    public void Put(string texto, string srcLang, string destLang, string textoTraduzido, string provedor = "google")
    {
        var hash = GerarHash(texto, srcLang, destLang, provedor);
        lock (_lockEscrita)
        {
            using var conn = AbrirConexao();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR REPLACE INTO traducoes
                (hash_origem, src_lang, dest_lang, texto_traduzido)
                VALUES ($h, $src, $dest, $trad);
                """;
            cmd.Parameters.AddWithValue("$h", hash);
            cmd.Parameters.AddWithValue("$src", srcLang);
            cmd.Parameters.AddWithValue("$dest", destLang);
            cmd.Parameters.AddWithValue("$trad", textoTraduzido);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public Dictionary<string, string> GetMany(
        IReadOnlyList<string> textos,
        string srcLang,
        string destLang,
        string provedor = "google")
    {
        var resultados = new Dictionary<string, string>(StringComparer.Ordinal);
        if (textos.Count == 0)
            return resultados;

        var hashParaTexto = new Dictionary<string, string>(textos.Count, StringComparer.Ordinal);
        foreach (var t in textos)
        {
            var h = GerarHash(t, srcLang, destLang, provedor);
            hashParaTexto[h] = t;
        }

        var hashes = hashParaTexto.Keys.ToList();
        using var conn = AbrirConexao();

        for (var i = 0; i < hashes.Count; i += ChunkParametros)
        {
            var count = Math.Min(ChunkParametros, hashes.Count - i);
            using var cmd = conn.CreateCommand();
            var sb = new StringBuilder(64 + count * 6);
            sb.Append("SELECT hash_origem, texto_traduzido FROM traducoes WHERE hash_origem IN (");
            for (var j = 0; j < count; j++)
            {
                if (j > 0)
                    sb.Append(',');
                var paramName = $"$p{j}";
                sb.Append(paramName);
                cmd.Parameters.AddWithValue(paramName, hashes[i + j]);
            }
            sb.Append(");");
            cmd.CommandText = sb.ToString();

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var hOrigem = reader.GetString(0);
                if (!reader.IsDBNull(1) && hashParaTexto.TryGetValue(hOrigem, out var orig))
                    resultados[orig] = reader.GetString(1);
            }
        }

        return resultados;
    }

    public void PutMany(
        IReadOnlyDictionary<string, string> itens,
        string srcLang = "auto",
        string destLang = "pt",
        string provedor = "google")
    {
        if (itens.Count == 0)
            return;

        lock (_lockEscrita)
        {
            using var conn = AbrirConexao();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR REPLACE INTO traducoes
                (hash_origem, src_lang, dest_lang, texto_traduzido)
                VALUES ($h, $src, $dest, $trad);
                """;
            var pHash = cmd.Parameters.Add("$h", SqliteType.Text);
            var pSrc = cmd.Parameters.Add("$src", SqliteType.Text);
            var pDest = cmd.Parameters.Add("$dest", SqliteType.Text);
            var pTrad = cmd.Parameters.Add("$trad", SqliteType.Text);
            pSrc.Value = srcLang;
            pDest.Value = destLang;
            cmd.Prepare();

            foreach (var (texto, trad) in itens)
            {
                pHash.Value = GerarHash(texto, srcLang, destLang, provedor);
                pTrad.Value = trad;
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public long ContarTraducoes()
    {
        using var conn = AbrirConexao();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM traducoes;";
        var result = cmd.ExecuteScalar();
        return result is null ? 0 : Convert.ToInt64(result);
    }

    public long ObterTamanhoBytes() => File.Exists(DbPath) ? new FileInfo(DbPath).Length : 0;

    public void LimparTudo()
    {
        lock (_lockEscrita)
        {
            using var conn = AbrirConexao();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM traducoes;";
                cmd.ExecuteNonQuery();
            }

            ExecutarPragmaSilencioso(conn, "PRAGMA wal_checkpoint(TRUNCATE);");
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "VACUUM;";
                cmd.ExecuteNonQuery();
            }
            ExecutarPragmaSilencioso(conn, "PRAGMA wal_checkpoint(TRUNCATE);");
        }
    }

    private void InicializarBanco()
    {
        var pastaPai = Path.GetDirectoryName(DbPath);
        if (!string.IsNullOrWhiteSpace(pastaPai))
            Directory.CreateDirectory(pastaPai);

        lock (_lockEscrita)
        {
            using var conn = AbrirConexao();
            ExecutarPragma(conn, "PRAGMA journal_mode=WAL;");
            ExecutarPragma(conn, "PRAGMA synchronous=NORMAL;");

            using var tx = conn.BeginTransaction();
            int versaoAtual;
            using (var cmdVer = conn.CreateCommand())
            {
                cmdVer.Transaction = tx;
                cmdVer.CommandText = "PRAGMA user_version;";
                versaoAtual = Convert.ToInt32(cmdVer.ExecuteScalar() ?? 0);
            }

            using (var cmdCreate = conn.CreateCommand())
            {
                cmdCreate.Transaction = tx;
                cmdCreate.CommandText = """
                    CREATE TABLE IF NOT EXISTS traducoes (
                        hash_origem TEXT PRIMARY KEY,
                        src_lang TEXT,
                        dest_lang TEXT,
                        texto_traduzido TEXT,
                        data_criacao TIMESTAMP DEFAULT CURRENT_TIMESTAMP
                    );
                    """;
                cmdCreate.ExecuteNonQuery();
            }

            if (versaoAtual < SchemaVersion)
            {
                MigrarSchemaLegado(conn, tx);
                using var cmdSetVer = conn.CreateCommand();
                cmdSetVer.Transaction = tx;
                cmdSetVer.CommandText = $"PRAGMA user_version = {SchemaVersion};";
                cmdSetVer.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    private static void MigrarSchemaLegado(SqliteConnection conn, SqliteTransaction tx)
    {
        var existentes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "PRAGMA table_info(traducoes);";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                existentes.Add(reader.GetString(1));
        }

        foreach (var (nomeColuna, tipoColuna) in ColunasEsquemaV1)
        {
            if (existentes.Contains(nomeColuna))
                continue;
            using var alter = conn.CreateCommand();
            alter.Transaction = tx;
            alter.CommandText = $"ALTER TABLE traducoes ADD COLUMN {nomeColuna} {tipoColuna};";
            alter.ExecuteNonQuery();
        }
    }

    private static void ExecutarPragma(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void ExecutarPragmaSilencioso(SqliteConnection conn, string sql)
    {
        try
        {
            ExecutarPragma(conn, sql);
        }
        catch (SqliteException)
        {
        }
    }
}
