using System.Text;
using System.Text.RegularExpressions;
using Tdl.Domain.Subtitles;

namespace Tdl.Adapters.Media.Subtitles;

/// <summary>
/// Utilitário compatível com pysubs2.formats.substation.parse_tags para conversão de estilos SRT/TMP.
/// </summary>
internal static partial class AssTagParser
{
    public static string RenderizarComTagsHtml(string texto, DocumentoLegenda doc, string nomeEstilo, bool aplicarEstilos = true)
    {
        var baseItalic = doc.EhEstiloItalico(nomeEstilo);
        var baseUnderline = doc.EhEstiloSublinhado(nomeEstilo);
        var baseStrike = doc.EhEstiloTachado(nomeEstilo);

        var italic = baseItalic;
        var underline = baseUnderline;
        var strike = baseStrike;

        var sb = new StringBuilder(texto.Length);
        var pos = 0;

        foreach (Match m in PadraoBlocoOverride().Matches(texto))
        {
            if (m.Index > pos)
                AnexarFragmento(sb, texto[pos..m.Index], aplicarEstilos, italic, underline, strike);

            var conteudo = m.Groups[1].Value;
            AplicarOverrides(conteudo, baseItalic, baseUnderline, baseStrike, ref italic, ref underline, ref strike);
            pos = m.Index + m.Length;
        }

        if (pos < texto.Length)
            AnexarFragmento(sb, texto[pos..], aplicarEstilos, italic, underline, strike);

        return sb.ToString();
    }

    private static void AnexarFragmento(StringBuilder sb, string fragmento, bool aplicar, bool italic, bool underline, bool strike)
    {
        if (fragmento.Length == 0)
            return;

        var f = fragmento;
        if (aplicar)
        {
            if (italic) f = $"<i>{f}</i>";
            if (underline) f = $"<u>{f}</u>";
            if (strike) f = $"<s>{f}</s>";
        }
        sb.Append(f);
    }

    private static void AplicarOverrides(
        string bloco,
        bool baseItalic,
        bool baseUnderline,
        bool baseStrike,
        ref bool italic,
        ref bool underline,
        ref bool strike)
    {
        foreach (Match m in PadraoComandoOverride().Matches(bloco))
        {
            var tag = m.Groups[1].Value;
            var arg = m.Groups[2].Value;
            switch (tag)
            {
                case "i":
                    italic = arg switch { "1" => true, "0" => false, _ => baseItalic };
                    break;
                case "u":
                    underline = arg switch { "1" => true, "0" => false, _ => baseUnderline };
                    break;
                case "s":
                    strike = arg switch { "1" => true, "0" => false, _ => baseStrike };
                    break;
                case "r":
                    italic = baseItalic;
                    underline = baseUnderline;
                    strike = baseStrike;
                    break;
            }
        }
    }

    [GeneratedRegex(@"\{([^}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoBlocoOverride();

    [GeneratedRegex(@"\\(i|u|s|r)([01]?)", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoComandoOverride();
}
