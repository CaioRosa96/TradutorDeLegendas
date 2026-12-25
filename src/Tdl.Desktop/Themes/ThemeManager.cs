using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Tdl.Presentation.Themes;

namespace Tdl.Desktop.Themes;

/// <summary>
/// Aplica dinamicamente PaletaTema nos recursos do Avalonia e notifica janelas abertas.
/// </summary>
public static class ThemeManager
{
    public static event Action<PaletaTema>? TemaAplicado;

    public static PaletaTema PaletaAtual => CatalogoTemas.ObterPaletaAtiva();

    public static IBrush BrushDe(string hex) => new SolidColorBrush(Color.Parse(hex));

    public static IBrush BrushToken(string tokenSnakeCase) => BrushDe(PaletaAtual.ObterCorPorToken(tokenSnakeCase));

    public static FontFamily FonteAtual => new(PaletaAtual.FonteUi);

    public static CornerRadius RaioAtual => new(PaletaAtual.RaioCard);

    public static Thickness BordaAtual => new(PaletaAtual.BordaLargura);

    public static void AplicarTema(string chaveTema, Action<string>? persistirPreferencia = null)
    {
        var paleta = CatalogoTemas.DefinirTema(chaveTema, persistirPreferencia);
        AplicarNosRecursos(paleta);
        TemaAplicado?.Invoke(paleta);
    }

    public static void AplicarNosRecursos(PaletaTema paleta)
    {
        var app = Avalonia.Application.Current;
        if (app is null)
            return;

        app.RequestedThemeVariant = string.Equals(paleta.ModoAparencia, "Light", StringComparison.OrdinalIgnoreCase)
            ? ThemeVariant.Light
            : ThemeVariant.Dark;

        var res = app.Resources;
        res["BgJanela"] = BrushDe(paleta.BgJanela);
        res["BgSidebar"] = BrushDe(paleta.BgSidebar);
        res["BgCard"] = BrushDe(paleta.BgCard);
        res["BgCardHover"] = BrushDe(paleta.BgCardHover);
        res["BordaCard"] = BrushDe(paleta.BordaCard);
        res["DestaqueAzul"] = BrushDe(paleta.DestaqueAzul);
        res["DestaqueAzulHover"] = BrushDe(paleta.DestaqueAzulHover);
        res["DestaqueVerde"] = BrushDe(paleta.DestaqueVerde);
        res["DestaqueVerdeHover"] = BrushDe(paleta.DestaqueVerdeHover);
        res["DestaqueVermelho"] = BrushDe(paleta.DestaqueVermelho);
        res["DestaqueVermelhoHover"] = BrushDe(paleta.DestaqueVermelhoHover);
        res["BtnDestaqueTxt"] = BrushDe(paleta.BtnDestaqueTxt);
        res["TextoPrincipal"] = BrushDe(paleta.TextoPrincipal);
        res["TextoSecundario"] = BrushDe(paleta.TextoSecundario);
        res["TextoEscuro"] = BrushDe(paleta.TextoEscuro);
        res["BgConsole"] = BrushDe(paleta.BgConsole);
        res["ComboBg"] = BrushDe(paleta.ComboBg);
        res["ComboBtn"] = BrushDe(paleta.ComboBtn);
        res["ProgressbarBg"] = BrushDe(paleta.ProgressbarBg);
        res["BadgeExtMkvBg"] = BrushDe(paleta.BadgeExtMkvBg);
        res["BadgeExtMkvTxt"] = BrushDe(paleta.BadgeExtMkvTxt);
        res["BadgeExtOutrosBg"] = BrushDe(paleta.BadgeExtOutrosBg);
        res["BadgeExtOutrosTxt"] = BrushDe(paleta.BadgeExtOutrosTxt);
        res["BadgeFluxoBg"] = BrushDe(paleta.BadgeFluxoBg);
        res["BadgeFluxoTxt"] = BrushDe(paleta.BadgeFluxoTxt);
        res["FonteUi"] = new FontFamily(paleta.FonteUi);
        res["RaioCard"] = new CornerRadius(paleta.RaioCard);
        res["BordaLargura"] = new Thickness(paleta.BordaLargura);
    }
}
