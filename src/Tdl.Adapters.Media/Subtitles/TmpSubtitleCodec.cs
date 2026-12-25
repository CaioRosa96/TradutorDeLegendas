using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Tdl.Domain.Subtitles;

namespace Tdl.Adapters.Media.Subtitles;

/// <summary>
/// Parser e serializador TMP (.txt) com fidelidade 1:1 ao TmpFormat do pysubs2 1.8.1.
/// </summary>
public static partial class TmpSubtitleCodec
{
    private const long MaxRepresentableTimeMs = 359_999_990;

    public static bool PareceFormato(string conteudo)
    {
        if (AssSsaSubtitleCodec.PareceFormato(conteudo))
            return false;
        foreach (var linha in conteudo.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (PadraoLinhaTmp().IsMatch(linha))
                return true;
        }
        return false;
    }

    public static DocumentoLegenda Parse(string conteudo)
    {
        var doc = new DocumentoLegenda { Formato = FormatoLegenda.Tmp };
        var linhas = conteudo.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');

        for (var i = 0; i < linhas.Length; i++)
        {
            var linha = linhas[i];
            var m = PadraoLinhaTmp().Match(linha);
            if (!m.Success)
                continue;

            var startMs = ((long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 60)
                + long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) * 60_000
                + long.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) * 1000;

            var lenComQuebra = i < linhas.Length - 1 ? linha.Length + 1 : linha.Length;
            var endGuess = startMs + 500 + (lenComQuebra * 67L);
            var texto = PrepararTextoEntrada(m.Groups[4].Value);

            doc.Eventos.Add(new EventoLegenda
            {
                Tipo = "Dialogue",
                InicioMs = startMs,
                FimMs = endGuess,
                Estilo = "Default",
                Texto = texto,
            });
        }

        for (var i = 0; i < doc.Eventos.Count - 1; i++)
            doc.Eventos[i].FimMs = Math.Min(doc.Eventos[i].FimMs, doc.Eventos[i + 1].InicioMs);

        return doc;
    }

    public static string Serialize(DocumentoLegenda doc)
    {
        var sb = new StringBuilder();
        foreach (var ev in doc.Eventos)
        {
            if (ev.EhComentario)
                continue;

            var start = MsParaTimestampTmp(ev.InicioMs);
            var textoNormalizado = ev.Texto
                .Replace(@"\h", " ", StringComparison.Ordinal)
                .Replace(@"\n", "\n", StringComparison.Ordinal)
                .Replace(@"\N", "\n", StringComparison.Ordinal);

            var renderizado = AssTagParser.RenderizarComTagsHtml(textoNormalizado, doc, ev.Estilo, aplicarEstilos: true).Trim();
            renderizado = PadraoMultiplasQuebras().Replace(renderizado, "|");
            sb.Append(start).Append(':').Append(renderizado).Append('\n');
        }
        return sb.ToString();
    }

    private static string PrepararTextoEntrada(string texto)
    {
        var res = texto.Replace("|", @"\N", StringComparison.Ordinal);
        res = PadraoAbrirU().Replace(res, @"{\u1}");
        return PadraoOutraTagHtml().Replace(res, string.Empty);
    }

    private static string MsParaTimestampTmp(long ms)
    {
        ms = Math.Clamp(ms, 0, MaxRepresentableTimeMs);
        var h = ms / 3_600_000;
        var resto = ms % 3_600_000;
        var min = resto / 60_000;
        var seg = (resto % 60_000) / 1000;
        return string.Create(CultureInfo.InvariantCulture, $"{h:D2}:{min:D2}:{seg:D2}");
    }

    [GeneratedRegex(@"^(\d{1,2}):(\d{2}):(\d{2}):(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoLinhaTmp();

    [GeneratedRegex(@"< *u *>", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoAbrirU();

    [GeneratedRegex(@"< */? *[a-zA-Z][^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoOutraTagHtml();

    [GeneratedRegex(@"\n+", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoMultiplasQuebras();
}
