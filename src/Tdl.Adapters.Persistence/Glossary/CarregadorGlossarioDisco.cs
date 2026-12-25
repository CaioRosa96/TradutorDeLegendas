using System.Text;
using Tdl.Domain.Glossary;
using Tdl.Domain.Ports;

namespace Tdl.Adapters.Persistence.Glossary;

/// <summary>
/// Carregador de arquivos glossario.txt e glossarios/*.txt com suporte a diretivas # Alias:.
/// </summary>
public sealed class CarregadorGlossarioDisco
{
    public const string ConteudoGlobalPadrao = """
        # Dicionário / Glossário de Proteção
        # Adicione as palavras que você NÃO quer que o Google traduza errado.
        # Formato 1: Palavra Original = Palavra Destino
        # Formato 2: Apenas a Palavra (protege contra qualquer mudança)
        # Exemplos:
        # The Force=A Força
        # Hogwarts
        # Goku
        """;

    public const string ConteudoLeiaMe = """
        Coloque aqui dicionários específicos de animes (ex: Bleach.txt, One Piece.txt).
        Se o nome do vídeo que está sendo traduzido contiver o nome do arquivo, este dicionário será carregado automaticamente junto com o global.
        """;

    public string ArquivoGlobal { get; }
    public string DiretorioGlossarios { get; }

    public CarregadorGlossarioDisco(string? arquivoGlobal = null, string? diretorioGlossarios = null, string? diretorioBase = null)
    {
        var baseDir = diretorioBase ?? AppContext.BaseDirectory;
        ArquivoGlobal = string.IsNullOrWhiteSpace(arquivoGlobal)
            ? Path.Combine(baseDir, "glossario.txt")
            : Path.GetFullPath(arquivoGlobal);
        DiretorioGlossarios = string.IsNullOrWhiteSpace(diretorioGlossarios)
            ? Path.Combine(baseDir, "glossarios")
            : Path.GetFullPath(diretorioGlossarios);
    }

    public string GarantirEstrutura()
    {
        try
        {
            Directory.CreateDirectory(DiretorioGlossarios);
            if (!File.Exists(ArquivoGlobal))
                File.WriteAllText(ArquivoGlobal, ConteudoGlobalPadrao + Environment.NewLine, new UTF8Encoding(false));

            var leiaMe = Path.Combine(DiretorioGlossarios, "LEIA_ME.txt");
            if (!File.Exists(leiaMe))
                File.WriteAllText(leiaMe, ConteudoLeiaMe + Environment.NewLine, new UTF8Encoding(false));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return DiretorioGlossarios;
    }

    public EscudoGlossario Carregar(
        string? videoFilename = null,
        bool habilitarAutoAlimentar = false,
        IBuscadorEntidadesPort? buscadorEntidades = null)
    {
        GarantirEstrutura();
        var escudo = new EscudoGlossario();

        if (File.Exists(ArquivoGlobal))
            CarregarArquivoNoEscudo(ArquivoGlobal, escudo);

        var encontrouEspecifico = CarregarEspecificosVideo(videoFilename, escudo);
        if (!string.IsNullOrWhiteSpace(videoFilename) && !encontrouEspecifico && habilitarAutoAlimentar && buscadorEntidades is not null)
        {
            try
            {
                var nomes = buscadorEntidades.BuscarNomesPropriosAsync(videoFilename).GetAwaiter().GetResult();
                foreach (var nome in nomes)
                {
                    if (!string.IsNullOrWhiteSpace(nome) && !escudo.MapaTermos.ContainsKey(nome))
                        escudo.DefinirTermo(nome, nome);
                }
            }
            catch (Exception)
            {
            }
        }

        return escudo;
    }

    private bool CarregarEspecificosVideo(string? videoFilename, EscudoGlossario escudo)
    {
        if (string.IsNullOrWhiteSpace(videoFilename) || !Directory.Exists(DiretorioGlossarios))
            return false;

        var encontrou = false;
        var videoNorm = NormalizarNome(videoFilename);

        foreach (var caminho in Directory.EnumerateFiles(DiretorioGlossarios, "*.txt"))
        {
            var nomeArq = Path.GetFileName(caminho);
            if (string.Equals(nomeArq, "leia_me.txt", StringComparison.OrdinalIgnoreCase))
                continue;

            var nomeAnime = NormalizarNome(Path.GetFileNameWithoutExtension(nomeArq));
            var aliases = ExtrairAliasesArquivo(caminho).Select(NormalizarNome);

            if (videoNorm.Contains(nomeAnime, StringComparison.Ordinal)
                || aliases.Any(a => a.Length > 0 && videoNorm.Contains(a, StringComparison.Ordinal)))
            {
                CarregarArquivoNoEscudo(caminho, escudo);
                encontrou = true;
            }
        }

        return encontrou;
    }

    private static string NormalizarNome(string valor) =>
        valor.ToLowerInvariant().Replace('_', ' ').Replace('-', ' ');

    public static List<string> ExtrairAliasesArquivo(string caminho)
    {
        var aliases = new List<string>();
        try
        {
            foreach (var linha in File.ReadLines(caminho, Encoding.UTF8))
            {
                var limpa = linha.Trim();
                if (!limpa.StartsWith("# alias:", StringComparison.OrdinalIgnoreCase))
                    continue;
                var idx = limpa.IndexOf(':');
                if (idx < 0 || idx >= limpa.Length - 1)
                    continue;
                foreach (var parte in limpa[(idx + 1)..].Split(','))
                {
                    var alias = parte.Trim().ToLowerInvariant();
                    if (alias.Length > 0)
                        aliases.Add(alias);
                }
            }
        }
        catch (IOException)
        {
        }
        return aliases;
    }

    private static void CarregarArquivoNoEscudo(string caminho, EscudoGlossario escudo)
    {
        try
        {
            foreach (var linhaBruta in File.ReadLines(caminho, Encoding.UTF8))
            {
                var linha = linhaBruta.Trim();
                if (linha.Length == 0 || linha.StartsWith('#'))
                    continue;

                var idxIgual = linha.IndexOf('=');
                if (idxIgual >= 0)
                {
                    var src = linha[..idxIgual].Trim();
                    var tgt = linha[(idxIgual + 1)..].Trim();
                    if (src.Length > 0)
                        escudo.DefinirTermo(src, tgt);
                }
                else
                {
                    escudo.DefinirTermo(linha, linha);
                }
            }
        }
        catch (IOException)
        {
        }
    }
}
