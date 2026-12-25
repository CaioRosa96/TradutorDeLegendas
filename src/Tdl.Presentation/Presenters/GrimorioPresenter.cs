using System.Text;

namespace Tdl.Presentation.Presenters;

/// <summary>
/// Metadados e termos carregados de um arquivo de glossário para exibição no Grimório.
/// </summary>
public sealed record DadosGlossario(
    string Caminho,
    IReadOnlyList<string> Termos,
    string Tipo);

/// <summary>
/// Presenter puro (Zero-GUI) para indexar, filtrar e formatar glossários globais e por anime.
/// </summary>
public static class GrimorioPresenter
{
    public const string ArquivoIgnorado = "leia_me.txt";
    public const string ExtensaoGlossario = ".txt";

    public static List<string> LerTermos(string caminho)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(caminho) || !File.Exists(caminho))
                return [];

            var termos = new List<string>();
            foreach (var linhaBruta in File.ReadLines(caminho, Encoding.UTF8))
            {
                var linha = linhaBruta.Trim();
                if (linha.Length > 0 && !linha.StartsWith('#'))
                    termos.Add(linha);
            }
            return termos;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return [];
        }
    }

    public static Dictionary<string, DadosGlossario> Carregar(
        string? arquivoGlobal,
        string? pastaGlossarios,
        string rotuloGlobal)
    {
        var glossarios = new Dictionary<string, DadosGlossario>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(arquivoGlobal) && File.Exists(arquivoGlobal))
            glossarios[rotuloGlobal] = new DadosGlossario(arquivoGlobal, LerTermos(arquivoGlobal), "global");

        if (!string.IsNullOrWhiteSpace(pastaGlossarios) && Directory.Exists(pastaGlossarios))
        {
            var arquivos = Directory.EnumerateFiles(pastaGlossarios)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

            foreach (var caminho in arquivos)
            {
                var nome = Path.GetFileName(caminho);
                if (!nome.EndsWith(ExtensaoGlossario, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(nome, ArquivoIgnorado, StringComparison.OrdinalIgnoreCase))
                    continue;

                var chave = Path.GetFileNameWithoutExtension(nome);
                glossarios[chave] = new DadosGlossario(caminho, LerTermos(caminho), "anime");
            }
        }

        return glossarios;
    }

    public static List<string> Filtrar(IEnumerable<string> nomes, string? termoBusca)
    {
        var termo = (termoBusca ?? string.Empty).Trim().ToLowerInvariant();
        if (termo.Length == 0)
            return [.. nomes];

        return nomes.Where(n => n.Contains(termo, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static string RotuloBotao(string nome, DadosGlossario dados) =>
        $"{nome} [{dados.Termos.Count}]";

    public static IReadOnlyList<string> TermosDe(IReadOnlyDictionary<string, DadosGlossario> glossarios, string nome) =>
        glossarios.TryGetValue(nome, out var dados) ? [.. dados.Termos] : [];

    public static string TextoTermos(IEnumerable<string> termos) => string.Join('\n', termos);

    public static string? Primeiro(IReadOnlyDictionary<string, DadosGlossario> glossarios) =>
        glossarios.Keys.FirstOrDefault();
}
