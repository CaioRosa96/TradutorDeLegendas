using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Presenters;

namespace Tdl.Desktop.Modals;

/// <summary>
/// Modal de inspeção e busca do Grimório de Glossários (Anti-Alucinação).
/// </summary>
public sealed class ModalGrimorioWindow : Window
{
    private readonly DependenciasDesktopContext _ctx;
    private readonly Dictionary<string, DadosGlossario> _glossarios;
    private readonly TextBox _txtBusca;
    private readonly StackPanel _listaAnimes;
    private readonly TextBlock _lblAnimeAtual;
    private readonly TextBlock _lblBadgeTermos;
    private readonly TextBox _txtTermos;

    public ModalGrimorioWindow(DependenciasDesktopContext ctx)
    {
        _ctx = ctx;
        var p = ThemeManager.PaletaAtual;

        Title = ServicoI18n.T("modal_grimorio_titulo");
        Width = 720;
        Height = 500;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ThemeManager.BrushDe(p.BgJanela);

        var pasta = _ctx.CarregadorGlossario.GarantirEstrutura();
        _glossarios = GrimorioPresenter.Carregar(
            _ctx.CarregadorGlossario.ArquivoGlobal,
            pasta,
            ServicoI18n.T("grimorio_glossario_global"));

        var root = new DockPanel { LastChildFill = true };

        var topoDock = new DockPanel { LastChildFill = false };
        topoDock.Children.Add(FabricaControlesUi.CriarLabel(ServicoI18n.T("grimorio_titulo_topo"), 12, negrito: true));
        var btnPasta = FabricaControlesUi.CriarBotao(
            ServicoI18n.T("btn_abrir_explorer"),
            EstiloBotao.Secundario,
            altura: 26,
            aoClicar: () => DependenciasDesktopContext.AbrirPastaNoSistema(_ctx.CarregadorGlossario.GarantirEstrutura()));
        DockPanel.SetDock(btnPasta, Dock.Right);
        topoDock.Children.Add(btnPasta);

        var topo = new Border
        {
            Background = ThemeManager.BrushDe(p.BgSidebar),
            BorderBrush = ThemeManager.BrushDe(p.BordaCard),
            BorderThickness = new Thickness(0, 0, 0, p.BordaLargura),
            Padding = new Thickness(12, 8),
            Child = topoDock,
        };
        DockPanel.SetDock(topo, Dock.Top);
        root.Children.Add(topo);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("250,*"),
            Margin = new Thickness(8),
        };

        var colEsqDock = new DockPanel { LastChildFill = true };
        _txtBusca = new TextBox
        {
            Watermark = ServicoI18n.T("grimorio_busca_placeholder"),
            Height = 28,
            Margin = new Thickness(0, 0, 0, 6),
            FontFamily = new FontFamily(p.FonteUi),
            FontSize = 11,
            Background = ThemeManager.BrushDe(p.ComboBg),
            Foreground = ThemeManager.BrushDe(p.TextoPrincipal),
            BorderBrush = ThemeManager.BrushDe(p.BordaCard),
            BorderThickness = new Thickness(p.BordaLargura),
            CornerRadius = new CornerRadius(p.RaioCard),
        };
        _txtBusca.TextChanged += (_, _) => FiltrarLista();
        DockPanel.SetDock(_txtBusca, Dock.Top);
        colEsqDock.Children.Add(_txtBusca);

        _listaAnimes = new StackPanel { Spacing = 2 };
        colEsqDock.Children.Add(new ScrollViewer { Content = _listaAnimes });

        var colEsq = new Border
        {
            Background = ThemeManager.BrushDe(p.BgSidebar),
            BorderBrush = ThemeManager.BrushDe(p.BordaCard),
            BorderThickness = new Thickness(p.BordaLargura),
            CornerRadius = new CornerRadius(p.RaioCard),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 0, 8, 0),
            Child = colEsqDock,
        };
        Grid.SetColumn(colEsq, 0);
        grid.Children.Add(colEsq);

        var colDirDock = new DockPanel { LastChildFill = true };
        var cabecalhoDir = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 6) };
        _lblAnimeAtual = FabricaControlesUi.CriarLabel(ServicoI18n.T("grimorio_selecione_anime"), 12, negrito: true, tokenCor: "texto_secundario");
        _lblBadgeTermos = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10,
            Foreground = ThemeManager.BrushDe(p.TextoSecundario),
        };
        cabecalhoDir.Children.Add(_lblAnimeAtual);
        cabecalhoDir.Children.Add(_lblBadgeTermos);
        DockPanel.SetDock(cabecalhoDir, Dock.Top);
        colDirDock.Children.Add(cabecalhoDir);

        _txtTermos = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            Background = ThemeManager.BrushDe(p.BgConsole),
            Foreground = ThemeManager.BrushDe(p.TextoPrincipal),
            BorderBrush = ThemeManager.BrushDe(p.BordaCard),
            BorderThickness = new Thickness(p.BordaLargura),
            CornerRadius = new CornerRadius(p.RaioCard),
        };
        colDirDock.Children.Add(_txtTermos);

        var colDir = new Border
        {
            Background = ThemeManager.BrushDe(p.BgSidebar),
            BorderBrush = ThemeManager.BrushDe(p.BordaCard),
            BorderThickness = new Thickness(p.BordaLargura),
            CornerRadius = new CornerRadius(p.RaioCard),
            Padding = new Thickness(10),
            Child = colDirDock,
        };
        Grid.SetColumn(colDir, 1);
        grid.Children.Add(colDir);

        root.Children.Add(grid);
        Content = root;

        RenderizarBotoes(_glossarios.Keys);
        var primeiro = GrimorioPresenter.Primeiro(_glossarios);
        if (primeiro is not null)
            SelecionarAnime(primeiro);
    }

    private void FiltrarLista() =>
        RenderizarBotoes(GrimorioPresenter.Filtrar(_glossarios.Keys, _txtBusca.Text));

    private void RenderizarBotoes(IEnumerable<string> nomes)
    {
        _listaAnimes.Children.Clear();
        foreach (var nome in nomes)
        {
            if (!_glossarios.TryGetValue(nome, out var dados))
                continue;

            var btn = FabricaControlesUi.CriarBotao(
                GrimorioPresenter.RotuloBotao(nome, dados),
                EstiloBotao.Secundario,
                altura: 28,
                aoClicar: () => SelecionarAnime(nome));
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            btn.HorizontalContentAlignment = HorizontalAlignment.Left;
            _listaAnimes.Children.Add(btn);
        }
    }

    private void SelecionarAnime(string nome)
    {
        var termos = GrimorioPresenter.TermosDe(_glossarios, nome);
        _lblAnimeAtual.Text = ServicoI18n.Formatar("grimorio_anime_rotulo", nome);
        _lblAnimeAtual.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.TextoPrincipal);
        _lblBadgeTermos.Text = ServicoI18n.Formatar("grimorio_badge_termos", termos.Count);
        _txtTermos.Text = GrimorioPresenter.TextoTermos(termos);
    }
}
