using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Tdl.Domain.Subtitles;

namespace Tdl.Adapters.Media.Subtitles;

/// <summary>
/// Parser e serializador SRT (SubRip) com fidelidade 1:1 ao SubripFormat do pysubs2 1.8.1.
/// </summary>
public static partial class SrtSubtitleCodec
{
    private const long MaxRepresentableTimeMs = 359_999_990;

    public static bool PareceFormato(string conteudo)
    {
        foreach (var linha in conteudo.Split('\n'))
        {
            if (PadraoTimestamp().Matches(linha).Count == 2)
                return true;
        }
        return false;
    }

    public static DocumentoLegenda Parse(string conteudo)
    {
        var doc = new DocumentoLegenda { Formato = FormatoLegenda.Srt };
        var timestamps = new List<(long Inicio, long Fim)>();
        var linhasPorBloco = new List<List<string>>();

        var linhas = conteudo.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        for (var i = 0; i < linhas.Length; i++)
        {
            var linhaComQuebra = i < linhas.Length - 1 ? linhas[i] + "\n" : linhas[i];
            var stamps = PadraoTimestamp().Matches(linhaComQuebra);
            if (stamps.Count == 2)
            {
                timestamps.Add((TimestampParaMs(stamps[0]), TimestampParaMs(stamps[1])));
                linhasPorBloco.Add([]);
            }
            else if (timestamps.Count > 0)
            {
                linhasPorBloco[^1].Add(linhaComQuebra);
            }
        }

        for (var i = 0; i < timestamps.Count; i++)
        {
            doc.Eventos.Add(new EventoLegenda
            {
                Tipo = "Dialogue",
                InicioMs = timestamps[i].Inicio,
                FimMs = timestamps[i].Fim,
                Estilo = "Default",
                Texto = PrepararTextoEntrada(linhasPorBloco[i]),
            });
        }

        return doc;
    }

    public static string Serialize(DocumentoLegenda doc)
    {
        var sb = new StringBuilder();
        var numero = 1;

        foreach (var ev in doc.Eventos)
        {
            if (ev.EhComentario || ev.FimMs < ev.InicioMs)
                continue;

            var inicio = MsParaTimestamp(ev.InicioMs);
            var fim = MsParaTimestamp(ev.FimMs);
            var texto = PrepararTextoSaida(ev.Texto, doc, ev.Estilo);

            sb.Append(numero.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append(inicio).Append(" --> ").Append(fim).Append('\n');
            sb.Append(texto).Append("\n\n");
            numero++;
        }

        return sb.ToString();
    }

    private static string PrepararTextoEntrada(List<string> linhas)
    {
        if (linhas.Count >= 2
            && linhas.Take(linhas.Count - 1).All(static l => PadraoLinhaBranca().IsMatch(l))
            && PadraoIndiceBloco().IsMatch(linhas[^1]))
        {
            return string.Empty;
        }

        var s = string.Concat(linhas).Trim();
        s = PadraoIndiceFinalBloco().Replace(s, string.Empty);

        s = PadraoAbrirI().Replace(s, @"{\i1}");
        s = PadraoFecharI().Replace(s, @"{\i0}");
        s = PadraoAbrirS().Replace(s, @"{\s1}");
        s = PadraoFecharS().Replace(s, @"{\s0}");
        s = PadraoAbrirU().Replace(s, @"{\u1}");
        s = PadraoFecharU().Replace(s, @"{\u0}");
        s = PadraoAbrirB().Replace(s, @"{\b1}");
        s = PadraoFecharB().Replace(s, @"{\b0}");
        s = PadraoOutraTagHtml().Replace(s, string.Empty);
        s = s.Replace("\n", @"\N", StringComparison.Ordinal);
        return s;
    }

    private static string PrepararTextoSaida(string texto, DocumentoLegenda doc, string estilo)
    {
        var normalizado = texto
            .Replace(@"\h", " ", StringComparison.Ordinal)
            .Replace(@"\n", "\n", StringComparison.Ordinal)
            .Replace(@"\N", "\n", StringComparison.Ordinal);

        var renderizado = AssTagParser.RenderizarComTagsHtml(normalizado, doc, estilo, aplicarEstilos: true).Trim();
        return PadraoMultiplasQuebras().Replace(renderizado, "\n");
    }

    internal static long TimestampParaMs(Match m)
    {
        var h = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var min = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        var seg = long.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        var ms = long.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
        return ((h * 60 + min) * 60 + seg) * 1000 + ms;
    }

    internal static string MsParaTimestamp(long ms)
    {
        ms = Math.Clamp(ms, 0, MaxRepresentableTimeMs);
        var h = ms / 3_600_000;
        var resto = ms % 3_600_000;
        var min = resto / 60_000;
        resto %= 60_000;
        var seg = resto / 1000;
        var milis = resto % 1000;
        return string.Create(CultureInfo.InvariantCulture, $"{h:D2}:{min:D2}:{seg:D2},{milis:D3}");
    }

    [GeneratedRegex(@"(\d{1,2}):(\d{2}):(\d{2})[,.](\d{3})", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoTimestamp();

    [GeneratedRegex(@"^\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoLinhaBranca();

    [GeneratedRegex(@"^\s*\d+\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoIndiceBloco();

    [GeneratedRegex(@"\n+ *\d+ *$", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoIndiceFinalBloco();

    [GeneratedRegex(@"< *i *>", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoAbrirI();

    [GeneratedRegex(@"< */ *i *>", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoFecharI();

    [GeneratedRegex(@"< *s *>", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoAbrirS();

    [GeneratedRegex(@"< */ *s *>", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoFecharS();

    [GeneratedRegex(@"< *u *>", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoAbrirU();

    [GeneratedRegex(@"< */ *u *>", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoFecharU();

    [GeneratedRegex(@"< *b *>", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoAbrirB();

    [GeneratedRegex(@"< */ *b *>", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoFecharB();

    [GeneratedRegex(@"< */? *[a-zA-Z][^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoOutraTagHtml();

    [GeneratedRegex(@"\n+", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoMultiplasQuebras();
}
