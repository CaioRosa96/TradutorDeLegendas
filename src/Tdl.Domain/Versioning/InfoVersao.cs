namespace Tdl.Domain.Versioning;

/// <summary>
/// Fonte única da verdade para versão e edição da aplicação.
/// </summary>
public static class InfoVersao
{
    public const string Numero = "3.0.1";
    public const string NomeEdicao = "Lossless Modern UI";

    public static string Tag() => $"v{Numero}";

    public static string Completa() => $"v{Numero} ({NomeEdicao})";

    public static string TituloJanela(string nomeApp) => $"{nomeApp} — {Tag()}";

    public static string FormatarRotuloSobre(string templateI18n)
    {
        var textoVersao = templateI18n.Replace("{0}", Numero, StringComparison.Ordinal);
        return $"{textoVersao} ({NomeEdicao})";
    }
}
