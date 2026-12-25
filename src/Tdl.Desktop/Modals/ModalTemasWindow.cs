using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Presenters;
using Tdl.Presentation.Themes;

namespace Tdl.Desktop.Modals;

/// <summary>
/// Modal seletor dos 4 temas visuais (incluindo MS-DOS fósforo verde) via TemaPresenter.
/// </summary>
public sealed class ModalTemasWindow : Window
{
    private readonly DependenciasDesktopContext _ctx;
    private readonly Action<string> _aoTrocarTema;
    private readonly StackPanel _listaCards;

    public ModalTemasWindow(DependenciasDesktopContext ctx, Action<string> aoTrocarTema)
    {
        _ctx = ctx;
        _aoTrocarTema = aoTrocarTema;

        var p = ThemeManager.PaletaAtual;
        Title = ServicoI18n.T("modal_tema_titulo");
        Width = 480;
        Height = 420;
        MinWidth = 420;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ThemeManager.BrushDe(p.BgJanela);

        var root = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        root.Children.Add(FabricaControlesUi.CriarLabel(ServicoI18n.T("tema_titulo_topo"), 12, negrito: true));
        root.Children.Add(FabricaControlesUi.CriarLabel(ServicoI18n.T("tema_subtitulo"), 11, tokenCor: "texto_secundario"));

        _listaCards = new StackPanel { Spacing = 8 };
        root.Children.Add(new ScrollViewer { Content = _listaCards });

        Content = root;
        RenderizarCards();
    }

    private void RenderizarCards()
    {
        _listaCards.Children.Clear();
        var paletaAtual = ThemeManager.PaletaAtual;
        var itens = TemaPresenter.Listar(CatalogoTemas.ObterTemaAtivo(), CatalogoTemas.Temas.Keys);

        foreach (var item in itens)
        {
            var nome = ServicoI18n.T(item.ChaveNomeI18n);
            var desc = ServicoI18n.T(item.ChaveDescI18n);

            var dock = new DockPanel { LastChildFill = true };
            var btn = FabricaControlesUi.CriarBotao(
                ServicoI18n.T(item.ChaveBotaoI18n),
                item.Ativo ? EstiloBotao.Verde : EstiloBotao.Primario,
                altura: 28,
                larguraMinima: 88,
                aoClicar: () => SelecionarTema(item.Chave),
                paleta: paletaAtual);
            DockPanel.SetDock(btn, Dock.Right);
            dock.Children.Add(btn);

            var textos = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 12, 0) };
            textos.Children.Add(FabricaControlesUi.CriarLabel(item.FormatarRotulo(nome), 12, negrito: item.Ativo, paleta: paletaAtual));
            textos.Children.Add(FabricaControlesUi.CriarLabel(desc, 10.5, tokenCor: "texto_secundario", paleta: paletaAtual));
            dock.Children.Add(textos);

            var card = new Border
            {
                Background = ThemeManager.BrushDe(paletaAtual.ObterCorPorToken(item.TokenFundo)),
                BorderBrush = ThemeManager.BrushDe(paletaAtual.ObterCorPorToken(item.TokenBorda)),
                BorderThickness = new Thickness(paletaAtual.BordaLargura),
                CornerRadius = new CornerRadius(paletaAtual.RaioCard),
                Padding = new Thickness(12, 10),
                Child = dock,
            };
            _listaCards.Children.Add(card);
        }
    }

    private void SelecionarTema(string chave)
    {
        if (!TemaPresenter.ValidarChave(chave, CatalogoTemas.Temas))
            return;

        ThemeManager.AplicarTema(chave, c => _ctx.PreferenciasRepo.Atualizar(p => p.Tema = c));
        Background = ThemeManager.BrushDe(ThemeManager.PaletaAtual.BgJanela);
        _aoTrocarTema(chave);
        RenderizarCards();
    }
}
