using Avalonia.Controls;
using Tdl.Desktop.Modals.Config;
using Tdl.Desktop.Themes;
using Tdl.Presentation.Localization;

namespace Tdl.Desktop.Modals;

/// <summary>
/// Modal de configurações modularizado em 3 abas (Geral, Sistema e Sobre).
/// </summary>
public sealed class ModalConfiguracoesWindow : Window
{
    private readonly Action<string> _aoAlterarIdioma;
    private readonly TabItem _tabGeral;
    private readonly TabItem _tabSistema;
    private readonly TabItem _tabSobre;
    private readonly AbaGeralView _abaGeral;
    private readonly AbaSistemaView _abaSistema;
    private readonly AbaSobreView _abaSobre;

    public ModalConfiguracoesWindow(
        DependenciasDesktopContext ctx,
        Action<string> aoAlterarIdioma,
        Action aoSolicitarFechamentoApp)
    {
        _aoAlterarIdioma = aoAlterarIdioma;
        var p = ThemeManager.PaletaAtual;

        Title = ServicoI18n.T("modal_config_titulo");
        Width = 650;
        Height = 520;
        MinWidth = 580;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ThemeManager.BrushDe(p.BgJanela);

        _abaGeral = new AbaGeralView(ctx, AoIdiomaAlterado);
        _abaSistema = new AbaSistemaView(this, ctx);
        _abaSobre = new AbaSobreView(this, ctx, aoSolicitarFechamentoApp);

        _tabGeral = new TabItem { Header = ServicoI18n.T("aba_geral"), Content = _abaGeral };
        _tabSistema = new TabItem { Header = ServicoI18n.T("aba_sistema"), Content = _abaSistema };
        _tabSobre = new TabItem { Header = ServicoI18n.T("aba_sobre"), Content = _abaSobre };

        Content = new TabControl
        {
            Items = { _tabGeral, _tabSistema, _tabSobre },
        };
    }

    private void AoIdiomaAlterado(string codigoIdioma)
    {
        Title = ServicoI18n.T("modal_config_titulo");
        _tabGeral.Header = ServicoI18n.T("aba_geral");
        _tabSistema.Header = ServicoI18n.T("aba_sistema");
        _tabSobre.Header = ServicoI18n.T("aba_sobre");
        _abaGeral.RedefinirTextos();
        _abaSistema.RedefinirTextos();
        _abaSobre.RedefinirTextos();
        _aoAlterarIdioma(codigoIdioma);
    }
}
