using System.Text;
using System.Text.RegularExpressions;
using Tdl.Domain.Contracts;
using Tdl.Domain.Ports;

namespace Tdl.Domain.Glossary;

/// <summary>
/// Implementação pura e AOT-safe do escudo anti-alucinação com numeração determinística TKGLOSS.
/// </summary>
public sealed partial class EscudoGlossario : IEscudoTagsPort
{
    private readonly Dictionary<string, string> _mapaGlossario = new(StringComparer.Ordinal);
    private Dictionary<char, List<EntradaTermo>> _indicePorInicial = [];
    private bool _indiceSujo = true;

    private readonly record struct EntradaTermo(string ChaveLower, int OrdemPrioridade, string ValorDestino);
    private readonly record struct MatchTermo(int Start, int End, int OrdemPrioridade, string ValorDestino);

    public EscudoGlossario(IEnumerable<KeyValuePair<string, string>>? termos = null)
    {
        if (termos is not null)
        {
            foreach (var (chave, valor) in termos)
            {
                if (!string.IsNullOrEmpty(chave))
                    _mapaGlossario[chave] = valor;
            }
        }
    }

    public IReadOnlyDictionary<string, string> MapaTermos => _mapaGlossario;

    public void DefinirTermo(string origem, string destino)
    {
        if (string.IsNullOrEmpty(origem))
            return;
        _mapaGlossario[origem] = destino;
        _indiceSujo = true;
    }

    public void Limpar()
    {
        _mapaGlossario.Clear();
        _indiceSujo = true;
    }

    public (string TextoMascarado, Dictionary<string, string> MapaTokens) ApplyShield(string text)
    {
        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
        var temTags = PadraoTagsFormatacao().IsMatch(text);
        if (_mapaGlossario.Count == 0 && !temTags)
            return (text, mapping);

        var shielded = text;
        var counter = 0;

        if (temTags)
        {
            shielded = PadraoTagsFormatacao().Replace(shielded, match =>
            {
                var token = $"TKGLOSS{counter}T";
                mapping[token] = match.Value;
                counter++;
                return $" {token} ";
            });
        }

        if (_mapaGlossario.Count > 0)
        {
            GarantirIndiceCompilado();
            var matches = EncontrarMatchesDeterministico(shielded);
            if (matches.Count > 0)
            {
                var ordenados = new List<(int Ordem, int Start, int IdxMatch, string Valor)>(matches.Count);
                for (var i = 0; i < matches.Count; i++)
                {
                    var m = matches[i];
                    ordenados.Add((m.OrdemPrioridade, m.Start, i, m.ValorDestino));
                }

                ordenados.Sort(static (a, b) =>
                {
                    var cmp = a.Ordem.CompareTo(b.Ordem);
                    return cmp != 0 ? cmp : a.Start.CompareTo(b.Start);
                });

                var tokensPorMatch = new string[matches.Count];
                foreach (var item in ordenados)
                {
                    var token = $"TKGLOSS{counter}T";
                    mapping[token] = item.Valor;
                    tokensPorMatch[item.IdxMatch] = token;
                    counter++;
                }

                var sb = new StringBuilder(shielded.Length + matches.Count * 12);
                var pos = 0;
                for (var i = 0; i < matches.Count; i++)
                {
                    var m = matches[i];
                    sb.Append(shielded, pos, m.Start - pos);
                    sb.Append(' ').Append(tokensPorMatch[i]).Append(' ');
                    pos = m.End;
                }
                sb.Append(shielded, pos, shielded.Length - pos);
                shielded = sb.ToString();
            }
        }

        return (shielded, mapping);
    }

    public string RemoveShield(string text, IReadOnlyDictionary<string, string>? mapping)
    {
        if (mapping is null || mapping.Count == 0)
            return text;

        var finalText = PadraoTokenRestauracao().Replace(text, match =>
        {
            var chave = $"TKGLOSS{match.Groups[1].Value}T";
            return mapping.TryGetValue(chave, out var original) ? original : match.Value;
        });

        var linhas = finalText.Split('\n');
        for (var i = 0; i < linhas.Length; i++)
        {
            linhas[i] = PadraoEspacosHorizontais().Replace(linhas[i], " ").Trim();
        }

        finalText = string.Join('\n', linhas);
        finalText = PadraoEspacoAposTagChave().Replace(finalText, "$1");
        finalText = PadraoEspacoAposTagHtml().Replace(finalText, "$1");
        finalText = PadraoEspacoAntesFechamentoHtml().Replace(finalText, "$1");
        finalText = PadraoEspacoAntesPontuacao().Replace(finalText, "$1");
        return finalText;
    }

    public LinhaProtegida Proteger(string texto, int idLinha = 0)
    {
        var (mascarado, mapa) = ApplyShield(texto);
        return new LinhaProtegida(idLinha, texto, mascarado, mapa);
    }

    public string Restaurar(string textoTraduzido, LinhaProtegida payload) =>
        RemoveShield(textoTraduzido, payload.MapaTokens);

    private void GarantirIndiceCompilado()
    {
        if (!_indiceSujo)
            return;

        var chavesOrdenadas = _mapaGlossario.Keys
            .Where(static k => !string.IsNullOrEmpty(k))
            .OrderByDescending(static k => k.Length)
            .ToList();

        var indice = new Dictionary<char, List<EntradaTermo>>();
        var vistos = new HashSet<string>(StringComparer.Ordinal);

        for (var ordem = 0; ordem < chavesOrdenadas.Count; ordem++)
        {
            var chaveOriginal = chavesOrdenadas[ordem];
            var chaveLower = chaveOriginal.ToLowerInvariant();
            if (!vistos.Add(chaveLower))
                continue;

            var inicial = chaveLower[0];
            if (!indice.TryGetValue(inicial, out var lista))
            {
                lista = [];
                indice[inicial] = lista;
            }
            lista.Add(new EntradaTermo(chaveLower, ordem, _mapaGlossario[chaveOriginal]));
        }

        _indicePorInicial = indice;
        _indiceSujo = false;
    }

    private List<MatchTermo> EncontrarMatchesDeterministico(string texto)
    {
        var resultados = new List<MatchTermo>();
        var len = texto.Length;
        var pos = 0;

        while (pos < len)
        {
            if (pos > 0 && EhCaracterePalavra(texto[pos - 1]))
            {
                pos++;
                continue;
            }

            var cLower = char.ToLowerInvariant(texto[pos]);
            if (!_indicePorInicial.TryGetValue(cLower, out var candidatos))
            {
                pos++;
                continue;
            }

            var encontrou = false;
            for (var i = 0; i < candidatos.Count; i++)
            {
                var cand = candidatos[i];
                var candLen = cand.ChaveLower.Length;
                var end = pos + candLen;
                if (end > len)
                    continue;

                if (end < len && EhCaracterePalavra(texto[end]))
                    continue;

                if (string.Compare(texto, pos, cand.ChaveLower, 0, candLen, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    resultados.Add(new MatchTermo(pos, end, cand.OrdemPrioridade, cand.ValorDestino));
                    pos = end;
                    encontrou = true;
                    break;
                }
            }

            if (!encontrou)
                pos++;
        }

        return resultados;
    }

    private static bool EhCaracterePalavra(char c) => c == '_' || char.IsLetterOrDigit(c);

    [GeneratedRegex(@"(\{[^}\n]+\}|</?[a-zA-Z][^>\n]*>)", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoTagsFormatacao();

    [GeneratedRegex(@"\bT[ \t]*K[ \t]*G[ \t]*L[ \t]*O[ \t]*S[ \t]*S[ \t]*(\d+)[ \t]*T\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoTokenRestauracao();

    [GeneratedRegex(@"[ \t]+", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoEspacosHorizontais();

    [GeneratedRegex(@"(\{[^}\n]+\})[ \t]+", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoEspacoAposTagChave();

    [GeneratedRegex(@"(<[a-zA-Z][^>/\n]*>)[ \t]+", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoEspacoAposTagHtml();

    [GeneratedRegex(@"[ \t]+(</[a-zA-Z][^>\n]*>)", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoEspacoAntesFechamentoHtml();

    [GeneratedRegex(@"[ \t]+([!?,;:.])", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoEspacoAntesPontuacao();
}
