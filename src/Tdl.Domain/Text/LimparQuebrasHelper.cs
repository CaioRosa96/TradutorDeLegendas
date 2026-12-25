using System.Text.RegularExpressions;

namespace Tdl.Domain.Text;

/// <summary>
/// Compacta marcadores de quebra de linha ASS (\N e \n) removendo espaços injetados por motores de tradução.
/// </summary>
public static partial class LimparQuebrasHelper
{
    public static string Compactar(string texto)
    {
        var passo1 = PadraoQuebraMaiuscula().Replace(texto, @"\N");
        return PadraoQuebraMinuscula().Replace(passo1, @"\n");
    }

    [GeneratedRegex(@"\s*\\\s*N\s*", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoQuebraMaiuscula();

    [GeneratedRegex(@"\s*\\\s*n\s*", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoQuebraMinuscula();
}
