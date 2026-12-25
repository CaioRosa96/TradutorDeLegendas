using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Domain.Localization;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Themes;

namespace Tdl.Desktop.Views;

/// <summary>
/// Painel lateral compacto (240px) com parâmetros de idioma de origem, destino e saída.
/// </summary>
public sealed class SidebarView : Border
{
    private readonly Action<string> _onDestinoAlterado;
    private readonly TextBlock _lblTitulo;
    private readonly TextBlock _lblOrigem;
    private readonly ComboBox _cmbOrigem;
    private readonly TextBlock _lblDestino;
    private readonly ComboBox _cmbDestino;
    private readonly TextBlock _lblSaida;
    private readonly CheckBox _chkManter;
    private readonly TextBlock _lblEscudoTitulo;
    private readonly TextBlock _lblEscudoStatus;

    private List<string> _codigosOrigem = [.. Idiomas.OpcoesOrigemPadrao()];
    private string _codigoOrigemAtivo = "auto";
    private string _codigoDestinoAtivo = "pt";
    private bool _atualizandoCombos;

    public string IdiomaOrigem => _codigoOrigemAtivo;
    public string IdiomaDestino => _codigoDestinoAtivo;
    public bool ManterLegenda => _chkManter.IsChecked == true;

    public SidebarView(Action<string> onDestinoAlterado)
    {
        _onDestinoAlterado = onDestinoAlterado;
        Width = 240;
        Padding = new Thickness(12);

        var painel = new StackPanel { Spacing = 8 };

        _lblTitulo = FabricaControlesUi.CriarLabelSecao(ServicoI18n.T("sidebar_titulo"));
        painel.Children.Add(_lblTitulo);

        _lblOrigem = FabricaControlesUi.CriarLabel(ServicoI18n.T("origem_lbl"), 11, tokenCor: "texto_secundario");
        painel.Children.Add(_lblOrigem);

        _cmbOrigem = FabricaControlesUi.CriarComboBox([], null, 210);
        _cmbOrigem.SelectionChanged += (_, _) =>
        {
            if (_atualizandoCombos || _cmbOrigem.SelectedItem is not string rotulo)
                return;
            _codigoOrigemAtivo = Idiomas.NomeParaCodigoOrigem(rotulo);
        };
        painel.Children.Add(_cmbOrigem);

        _lblDestino = FabricaControlesUi.CriarLabel(ServicoI18n.T("destino_lbl"), 11, tokenCor: "texto_secundario");
        _lblDestino.Margin = new Thickness(0, 6, 0, 0);
        painel.Children.Add(_lblDestino);

        _cmbDestino = FabricaControlesUi.CriarComboBox([], null, 210);
        _cmbDestino.SelectionChanged += (_, _) =>
        {
            if (_atualizandoCombos || _cmbDestino.SelectedItem is not string rotulo)
                return;
            _codigoDestinoAtivo = Idiomas.NomeParaCodigoDestino(rotulo);
            _onDestinoAlterado(_codigoDestinoAtivo);
        };
        painel.Children.Add(_cmbDestino);

        _lblSaida = FabricaControlesUi.CriarLabel(ServicoI18n.T("saida_lbl"), 11, tokenCor: "texto_secundario");
        _lblSaida.Margin = new Thickness(0, 6, 0, 0);
        painel.Children.Add(_lblSaida);

        _chkManter = FabricaControlesUi.CriarSwitch(ServicoI18n.T("chk_manter"), false, _ => { });
        painel.Children.Add(_chkManter);

        _lblEscudoTitulo = FabricaControlesUi.CriarLabel(ServicoI18n.T("escudo_lbl"), 11, tokenCor: "texto_secundario");
        _lblEscudoTitulo.Margin = new Thickness(0, 10, 0, 0);
        painel.Children.Add(_lblEscudoTitulo);

        _lblEscudoStatus = FabricaControlesUi.CriarLabel(ServicoI18n.T("escudo_ativo"), 10.5, negrito: true, tokenCor: "destaque_verde");
        painel.Children.Add(_lblEscudoStatus);

        Child = painel;
        PopularCombos();
        AplicarTema(ThemeManager.PaletaAtual);
    }

    public void AtualizarOpcoesOrigem(IReadOnlyList<string> codigos, string valorPadrao)
    {
        _codigosOrigem = [.. codigos];
        _codigoOrigemAtivo = valorPadrao;
        PopularComboOrigem();
    }

    public void AplicarTema(PaletaTema p)
    {
        Background = ThemeManager.BrushDe(p.BgSidebar);
        BorderBrush = ThemeManager.BrushDe(p.BordaCard);
        BorderThickness = new Thickness(p.BordaLargura);
        CornerRadius = new CornerRadius(p.RaioCard);

        var fonte = new FontFamily(p.FonteUi);
        foreach (var lbl in new[] { _lblTitulo, _lblOrigem, _lblDestino, _lblSaida, _lblEscudoTitulo })
        {
            lbl.FontFamily = fonte;
            lbl.Foreground = ThemeManager.BrushDe(p.TextoSecundario);
        }

        _lblEscudoStatus.FontFamily = fonte;
        _lblEscudoStatus.Foreground = ThemeManager.BrushDe(p.DestaqueVerde);

        _chkManter.FontFamily = fonte;
        _chkManter.Foreground = ThemeManager.BrushDe(p.TextoPrincipal);

        FabricaControlesUi.ReaplicarComboBox(_cmbOrigem, p);
        FabricaControlesUi.ReaplicarComboBox(_cmbDestino, p);
    }

    public void RedefinirTextos()
    {
        _lblTitulo.Text = ServicoI18n.T("sidebar_titulo");
        _lblOrigem.Text = ServicoI18n.T("origem_lbl");
        _lblDestino.Text = ServicoI18n.T("destino_lbl");
        _lblSaida.Text = ServicoI18n.T("saida_lbl");
        _chkManter.Content = ServicoI18n.T("chk_manter");
        _lblEscudoTitulo.Text = ServicoI18n.T("escudo_lbl");
        _lblEscudoStatus.Text = ServicoI18n.T("escudo_ativo");
        PopularCombos();
    }

    private void PopularCombos()
    {
        PopularComboOrigem();
        PopularComboDestino();
    }

    private void PopularComboOrigem()
    {
        _atualizandoCombos = true;
        try
        {
            var idiomaUi = ServicoI18n.ObterIdioma();
            _cmbOrigem.Items.Clear();
            foreach (var cod in _codigosOrigem)
                _cmbOrigem.Items.Add(Idiomas.RotularOrigem(cod, idiomaUi));

            var alvo = Idiomas.RotularOrigem(_codigoOrigemAtivo, idiomaUi);
            _cmbOrigem.SelectedItem = _cmbOrigem.Items.Contains(alvo) ? alvo : _cmbOrigem.Items.FirstOrDefault();
        }
        finally
        {
            _atualizandoCombos = false;
        }
    }

    private void PopularComboDestino()
    {
        _atualizandoCombos = true;
        try
        {
            var idiomaUi = ServicoI18n.ObterIdioma();
            _cmbDestino.Items.Clear();
            foreach (var rotulo in Idiomas.OpcoesDestinoExibicao(idiomaUi))
                _cmbDestino.Items.Add(rotulo);

            var alvo = Idiomas.RotularDestino(_codigoDestinoAtivo, idiomaUi);
            _cmbDestino.SelectedItem = _cmbDestino.Items.Contains(alvo) ? alvo : _cmbDestino.Items.FirstOrDefault();
        }
        finally
        {
            _atualizandoCombos = false;
        }
    }
}
