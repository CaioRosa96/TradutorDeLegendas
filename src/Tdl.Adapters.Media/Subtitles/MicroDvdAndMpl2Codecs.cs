using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Tdl.Domain.Subtitles;

namespace Tdl.Adapters.Media.Subtitles;

/// <summary>
/// Codecs MicroDVD (.sub) e MPL2 compatíveis com a autodetecção de arquivos .txt/.sub do pysubs2.
/// </summary>
public static partial class MicroDvdAndMpl2Codecs
{
    public static bool PareceMicroDvd(string conteudo) =>
        PadraoLinhaMicroDvd().IsMatch(conteudo);

    public static bool PareceMpl2(string conteudo) =>
        PadraoLinhaMpl2().IsMatch(conteudo);

    public static DocumentoLegenda ParseMicroDvd(string conteudo, double fps = 23.976)
    {
        var doc = new DocumentoLegenda { Formato = FormatoLegenda.MicroDvd, Fps = fps };
        foreach (var rawLine in conteudo.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var m = PadraoLinhaMicroDvd().Match(rawLine);
            if (!m.Success)
                continue;

            var fIni = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var fFim = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var texto = m.Groups[3].Value.Replace("|", @"\N", StringComparison.Ordinal);

            doc.Eventos.Add(new EventoLegenda
            {
                InicioMs = (long)Math.Round(fIni * 1000.0 / fps),
                FimMs = (long)Math.Round(fFim * 1000.0 / fps),
                Texto = texto,
            });
        }
        return doc;
    }

    public static string SerializeMicroDvd(DocumentoLegenda doc)
    {
        var fps = doc.Fps > 0 ? doc.Fps : 23.976;
        var sb = new StringBuilder();
        foreach (var ev in doc.Eventos)
        {
            if (ev.EhComentario)
                continue;
            var fIni = (long)Math.Round(ev.InicioMs * fps / 1000.0);
            var fFim = (long)Math.Round(ev.FimMs * fps / 1000.0);
            var texto = ev.Texto.Replace(@"\N", "|", StringComparison.Ordinal).Replace(@"\n", "|", StringComparison.Ordinal);
            sb.Append('{').Append(fIni).Append("}{").Append(fFim).Append('}').Append(texto).Append('\n');
        }
        return sb.ToString();
    }

    public static DocumentoLegenda ParseMpl2(string conteudo)
    {
        var doc = new DocumentoLegenda { Formato = FormatoLegenda.Mpl2 };
        foreach (var rawLine in conteudo.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var m = PadraoLinhaMpl2().Match(rawLine);
            if (!m.Success)
                continue;

            var dIni = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var dFim = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var texto = m.Groups[3].Value.Replace("|", @"\N", StringComparison.Ordinal);

            doc.Eventos.Add(new EventoLegenda
            {
                InicioMs = dIni * 100,
                FimMs = dFim * 100,
                Texto = texto,
            });
        }
        return doc;
    }

    public static string SerializeMpl2(DocumentoLegenda doc)
    {
        var sb = new StringBuilder();
        foreach (var ev in doc.Eventos)
        {
            if (ev.EhComentario)
                continue;
            var texto = ev.Texto.Replace(@"\N", "|", StringComparison.Ordinal).Replace(@"\n", "|", StringComparison.Ordinal);
            sb.Append('[').Append(ev.InicioMs / 100).Append("][").Append(ev.FimMs / 100).Append(']').Append(texto).Append('\n');
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"^\{(\d+)\}\{(\d+)\}(.*)$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoLinhaMicroDvd();

    [GeneratedRegex(@"^\[(\d+)\]\[(\d+)\](.*)$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoLinhaMpl2();
}
