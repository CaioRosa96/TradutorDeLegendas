using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tdl.Desktop.Themes;
using Tdl.Presentation.Themes;

namespace Tdl.Desktop.Components;

public enum EstiloBotao
{
    Primario,
    Verde,
    Perigo,
    Secundario,
}

/// <summary>
/// Fábrica DRY de controles estilizados de acordo com a PaletaTema ativa.
/// </summary>
public static class FabricaControlesUi
{
    public static Border CriarCard(Control? filho = null, Thickness? padding = null, PaletaTema? paleta = null)
    {
        var p = paleta ?? ThemeManager.PaletaAtual;
        return new Border
        {
            Background = ThemeManager.BrushDe(p.BgCard),
            BorderBrush = ThemeManager.BrushDe(p.BordaCard),
            BorderThickness = new Thickness(p.BordaLargura),
            CornerRadius = new CornerRadius(p.RaioCard),
            Padding = padding ?? new Thickness(12, 8),
            Child = filho,
        };
    }

    public static TextBlock CriarLabelSecao(string texto, PaletaTema? paleta = null)
    {
        var p = paleta ?? ThemeManager.PaletaAtual;
        return new TextBlock
        {
            Text = texto,
            FontFamily = new FontFamily(p.FonteUi),
            FontSize = 10,
            FontWeight = FontWeight.Bold,
            Foreground = ThemeManager.BrushDe(p.TextoSecundario),
            Margin = new Thickness(2, 8, 2, 4),
        };
    }

    public static TextBlock CriarLabel(string texto, double tamanho = 11, bool negrito = false, string tokenCor = "texto_principal", PaletaTema? paleta = null)
    {
        var p = paleta ?? ThemeManager.PaletaAtual;
        return new TextBlock
        {
            Text = texto,
            FontFamily = new FontFamily(p.FonteUi),
            FontSize = tamanho,
            FontWeight = negrito ? FontWeight.Bold : FontWeight.Normal,
            Foreground = ThemeManager.BrushDe(p.ObterCorPorToken(tokenCor)),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
    }

    public static Button CriarBotao(
        string texto,
        EstiloBotao estilo = EstiloBotao.Primario,
        double altura = 28,
        double? larguraMinima = null,
        Action? aoClicar = null,
        PaletaTema? paleta = null)
    {
        var p = paleta ?? ThemeManager.PaletaAtual;
        var (bg, fg, border) = estilo switch
        {
            EstiloBotao.Verde => (p.DestaqueVerde, p.BtnDestaqueTxt, p.DestaqueVerde),
            EstiloBotao.Perigo => (p.DestaqueVermelho, p.BtnDestaqueTxt, p.DestaqueVermelho),
            EstiloBotao.Secundario => (p.BgCard, p.TextoPrincipal, p.BordaCard),
            _ => (p.DestaqueAzul, p.BtnDestaqueTxt, p.DestaqueAzul),
        };

        var btn = new Button
        {
            Content = texto,
            Height = altura,
            MinWidth = larguraMinima ?? 0,
            Padding = new Thickness(12, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = new FontFamily(p.FonteUi),
            FontSize = 11,
            FontWeight = estilo == EstiloBotao.Secundario ? FontWeight.Normal : FontWeight.Bold,
            Background = ThemeManager.BrushDe(bg),
            Foreground = ThemeManager.BrushDe(fg),
            BorderBrush = ThemeManager.BrushDe(border),
            BorderThickness = new Thickness(p.BordaLargura),
            CornerRadius = new CornerRadius(p.RaioCard),
        };

        if (aoClicar is not null)
            btn.Click += (_, _) => aoClicar();

        return btn;
    }

    public static void ReaplicarBotao(Button btn, EstiloBotao estilo, PaletaTema? paleta = null)
    {
        var p = paleta ?? ThemeManager.PaletaAtual;
        var (bg, fg, border) = estilo switch
        {
            EstiloBotao.Verde => (p.DestaqueVerde, p.BtnDestaqueTxt, p.DestaqueVerde),
            EstiloBotao.Perigo => (p.DestaqueVermelho, p.BtnDestaqueTxt, p.DestaqueVermelho),
            EstiloBotao.Secundario => (p.BgCard, p.TextoPrincipal, p.BordaCard),
            _ => (p.DestaqueAzul, p.BtnDestaqueTxt, p.DestaqueAzul),
        };

        btn.Background = ThemeManager.BrushDe(bg);
        btn.Foreground = ThemeManager.BrushDe(fg);
        btn.BorderBrush = ThemeManager.BrushDe(border);
        btn.BorderThickness = new Thickness(p.BordaLargura);
        btn.CornerRadius = new CornerRadius(p.RaioCard);
        btn.FontFamily = new FontFamily(p.FonteUi);
    }

    public static void ReaplicarCard(Border card, PaletaTema? paleta = null)
    {
        var p = paleta ?? ThemeManager.PaletaAtual;
        card.Background = ThemeManager.BrushDe(p.BgCard);
        card.BorderBrush = ThemeManager.BrushDe(p.BordaCard);
        card.BorderThickness = new Thickness(p.BordaLargura);
        card.CornerRadius = new CornerRadius(p.RaioCard);
    }

    public static ComboBox CriarComboBox(IEnumerable<string> itens, string? selecionado = null, double largura = 180, PaletaTema? paleta = null)
    {
        var p = paleta ?? ThemeManager.PaletaAtual;
        var cmb = new ComboBox
        {
            MinWidth = largura,
            Height = 28,
            FontFamily = new FontFamily(p.FonteUi),
            FontSize = 11,
            Background = ThemeManager.BrushDe(p.ComboBg),
            Foreground = ThemeManager.BrushDe(p.TextoPrincipal),
            BorderBrush = ThemeManager.BrushDe(p.BordaCard),
            BorderThickness = new Thickness(p.BordaLargura),
            CornerRadius = new CornerRadius(p.RaioCard),
        };

        foreach (var item in itens)
            cmb.Items.Add(item);

        if (selecionado is not null)
            cmb.SelectedItem = selecionado;
        else if (cmb.Items.Count > 0)
            cmb.SelectedIndex = 0;

        return cmb;
    }

    public static void ReaplicarComboBox(ComboBox cmb, PaletaTema? paleta = null)
    {
        var p = paleta ?? ThemeManager.PaletaAtual;
        cmb.FontFamily = new FontFamily(p.FonteUi);
        cmb.Background = ThemeManager.BrushDe(p.ComboBg);
        cmb.Foreground = ThemeManager.BrushDe(p.TextoPrincipal);
        cmb.BorderBrush = ThemeManager.BrushDe(p.BordaCard);
        cmb.BorderThickness = new Thickness(p.BordaLargura);
        cmb.CornerRadius = new CornerRadius(p.RaioCard);
    }

    public static CheckBox CriarSwitch(string texto, bool marcado, Action<bool> aoAlterar, PaletaTema? paleta = null)
    {
        var p = paleta ?? ThemeManager.PaletaAtual;
        var chk = new CheckBox
        {
            Content = texto,
            IsChecked = marcado,
            FontFamily = new FontFamily(p.FonteUi),
            FontSize = 11,
            Foreground = ThemeManager.BrushDe(p.TextoPrincipal),
            Margin = new Thickness(2, 2),
        };
        chk.IsCheckedChanged += (_, _) => aoAlterar(chk.IsChecked == true);
        return chk;
    }
}
