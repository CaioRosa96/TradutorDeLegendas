using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tdl.Adapters.Persistence.Preferences;
using Tdl.Adapters.Persistence.Sqlite;

namespace Tdl.Integration.Tests;

public sealed class PersistenceIntegrationTests : IDisposable
{
    private readonly string _tmpDir;

    public sealed record CacheHashGolden(string Provedor, string SrcLang, string DestLang, string Texto, string Sha256);

    public PersistenceIntegrationTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"tdl_int_pers_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tmpDir))
        {
            try { Directory.Delete(_tmpDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void CacheSqlite_Reproduz100PorCentoHashesGoldenV214()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "GoldenData", "cache_hashes_golden.json");
        var vetores = JsonSerializer.Deserialize<List<CacheHashGolden>>(
            File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;

        Assert.True(vetores.Count >= 50);
        foreach (var v in vetores)
        {
            var obtido = RepositorioCacheSqlite.GerarHash(v.Texto, v.SrcLang, v.DestLang, v.Provedor);
            Assert.Equal(v.Sha256, obtido);
        }
    }

    [Fact]
    public void CacheSqlite_MigraBancoLegadoV0EPreservaDados()
    {
        var dbLegado = Path.Combine(_tmpDir, "legado_v0.db");
        using (var conn = new SqliteConnection($"Data Source={dbLegado}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE traducoes (
                    hash_origem TEXT PRIMARY KEY,
                    texto_traduzido TEXT
                );
                """;
            cmd.ExecuteNonQuery();

            using var ins = conn.CreateCommand();
            ins.CommandText = "INSERT INTO traducoes (hash_origem, texto_traduzido) VALUES ($h, $t);";
            ins.Parameters.AddWithValue("$h", RepositorioCacheSqlite.GerarHash("Hello", "en", "pt", "google"));
            ins.Parameters.AddWithValue("$t", "Olá Legado");
            ins.ExecuteNonQuery();
        }

        var cache = new RepositorioCacheSqlite(dbLegado);
        Assert.Equal(1, cache.ObterVersaoSchema());
        Assert.Equal("Olá Legado", cache.Get("Hello", "en", "pt"));

        cache.Put("World", "en", "pt", "Mundo");
        Assert.Equal("Mundo", cache.Get("World", "en", "pt"));
    }

    [Fact]
    public async Task CacheSqlite_PutManyGetManyChunkedE20TasksConcorrentesSemLock()
    {
        var cache = new RepositorioCacheSqlite(Path.Combine(_tmpDir, "wal_stress.db"));

        // > 500 itens para validar chunking
        var lote550 = Enumerable.Range(0, 550).ToDictionary(i => $"Text {i}", i => $"Texto {i}");
        cache.PutMany(lote550, "en", "pt");
        var rec550 = cache.GetMany(lote550.Keys.ToList(), "en", "pt");
        Assert.Equal(550, rec550.Count);

        var tasks = Enumerable.Range(0, 20).Select(t => Task.Run(() =>
        {
            var lote = Enumerable.Range(0, 50).ToDictionary(i => $"T{t}_I{i}", i => $"Trad_{t}_{i}");
            cache.PutMany(lote, "en", "pt");
            var hits = cache.GetMany(lote.Keys.ToList(), "en", "pt");
            Assert.Equal(50, hits.Count);
        }));
        await Task.WhenAll(tasks);

        Assert.Equal(550 + 20 * 50, cache.ContarTraducoes());
        cache.LimparTudo();
        Assert.Equal(0, cache.ContarTraducoes());
        Assert.Equal(1, cache.ObterVersaoSchema());
    }

    [Fact]
    public async Task PreferenciasUsuario_EscritaAtomicaConcorrenteEPreservacaoExtras()
    {
        var arq = Path.Combine(_tmpDir, "preferencias.json");
        File.WriteAllText(arq, """{"idioma_app":"ja","chave_custom_futura":123}""");

        var repo = new PreferenciasUsuarioRepository(arq);
        Assert.Equal("ja", repo.Carregar().IdiomaApp);

        var tasks = Enumerable.Range(0, 10).Select(i => Task.Run(() =>
            repo.Atualizar(m => m.ModeloTraducao = $"modelo-{i}")));
        await Task.WhenAll(tasks);

        var textoFinal = File.ReadAllText(arq);
        using var doc = JsonDocument.Parse(textoFinal);
        Assert.Equal(123, doc.RootElement.GetProperty("chave_custom_futura").GetInt32());
        Assert.StartsWith("modelo-", doc.RootElement.GetProperty("modelo_traducao").GetString());
    }
}
