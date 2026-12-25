using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Themes;

namespace Tdl.Desktop.Views;

/// <summary>
/// Barra superior compacta com título da aplicação e botões Grimório, Visualizar e Configurações.
/// </summary>
public sealed class HeaderView : Border
{
    private readonly TextBlock _lblTitulo;
    private readonly Button _btnGrimorio;
    private readonly Button _btnTema;
    private readonly Button _btnConfig;

    public HeaderView(Action onGrimorio, Action onTema, Action onConfig)
    {
        Height = 44;
        Padding = new Thickness(12, 6);

        var dock = new DockPanel { LastChildFill = false };

        var esquerda = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _lblTitulo = FabricaControlesUi.CriarLabel(ServicoI18n.T("app_nome"), 13, negrito: true);
        esquerda.Children.Add(_lblTitulo);
        DockPanel.SetDock(esquerda, Dock.Left);
        dock.Children.Add(esquerda);

        var direita = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _btnGrimorio = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_grimorio"), EstiloBotao.Secundario, 28, null, onGrimorio);
        _btnTema = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_visualizar"), EstiloBotao.Secundario, 28, null, onTema);
        _btnConfig = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_config"), EstiloBotao.Secundario, 28, null, onConfig);

        direita.Children.Add(_btnGrimorio);
        direita.Children.Add(_btnTema);
        direita.Children.Add(_btnConfig);
        DockPanel.SetDock(direita, Dock.Right);
        dock.Children.Add(direita);

        Child = dock;
        AplicarTema(ThemeManager.PaletaAtual);
    }

    public void AplicarTema(PaletaTema p)
    {
        Background = ThemeManager.BrushDe(p.BgSidebar);
        BorderBrush = ThemeManager.BrushDe(p.BordaCard);
        BorderThickness = new Thickness(0, 0, 0, p.BordaLargura);

        _lblTitulo.Foreground = ThemeManager.BrushDe(p.TextoPrincipal);
        _lblTitulo.FontFamily = new FontFamily(p.FonteUi);

        FabricaControlesUi.ReaplicarBotao(_btnGrimorio, EstiloBotao.Secundario, p);
        FabricaControlesUi.ReaplicarBotao(_btnTema, EstiloBotao.Secundario, p);
        FabricaControlesUi.ReaplicarBotao(_btnConfig, EstiloBotao.Secundario, p);
    }

    public void RedefinirTextos()
    {
        _lblTitulo.Text = ServicoI18n.T("app_nome");
        _btnGrimorio.Content = ServicoI18n.T("btn_grimorio");
        _btnTema.Content = ServicoI18n.T("btn_visualizar");
        _btnConfig.Content = ServicoI18n.T("btn_config");
    }
}
