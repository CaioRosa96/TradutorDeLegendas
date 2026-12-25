using Avalonia;
using Avalonia.Controls;
using Tdl.Adapters.Translation.Configuration;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Presentation.Localization;

namespace Tdl.Desktop.Modals.Config;

/// <summary>
/// Aba Geral do modal de configurações (idioma da UI, provedor de tradução, switches e Whisper).
/// </summary>
public sealed class AbaGeralView : ScrollViewer
{
    private static readonly (string Chave, string ChaveI18n)[] Provedores =
    [
        ("google", "opt_provedor_google"),
        ("deepl", "opt_provedor_deepl"),
        ("gemini", "opt_provedor_gemini"),
        ("openai_compat", "opt_provedor_openai_compat"),
    ];

    private readonly DependenciasDesktopContext _ctx;
    private readonly Action<string> _aoAlterarIdioma;
    private readonly TextBlock _lblSecPref;
    private readonly TextBlock _lblIdiomaTit;
    private readonly ComboBox _cmbIdioma;
    private readonly TextBlock _lblProvedorTit;
    private readonly ComboBox _cmbProvedor;
    private readonly TextBlock _lblStatusProvedor;
    private readonly Button _btnAbrirEnv;
    private readonly CheckBox _swSom;
    private readonly CheckBox _swPasta;
    private readonly CheckBox _swAnilist;
    private readonly CheckBox _swAtualizacoes;
    private readonly TextBlock _lblSecIa;
    private readonly PainelSeletorWhisper _painelWhisper;
    private readonly CheckBox _swForcarWhisper;
    private bool _atualizando;

    public AbaGeralView(DependenciasDesktopContext ctx, Action<string> aoAlterarIdioma)
    {
        _ctx = ctx;
        _aoAlterarIdioma = aoAlterarIdioma;

        var stack = new StackPanel { Spacing = 8, Margin = new Thickness(12, 8) };
        var prefs = _ctx.PreferenciasRepo.Carregar();

        _lblSecPref = FabricaControlesUi.CriarLabelSecao(ServicoI18n.T("sec_preferencias"));
        stack.Children.Add(_lblSecPref);

        var dockIdioma = new DockPanel { LastChildFill = false };
        _lblIdiomaTit = FabricaControlesUi.CriarLabel(ServicoI18n.T("lbl_idioma_app"));
        DockPanel.SetDock(_lblIdiomaTit, Dock.Left);
        dockIdioma.Children.Add(_lblIdiomaTit);

        _cmbIdioma = FabricaControlesUi.CriarComboBox(
            ServicoI18n.OrdemIdiomas.Select(c => ServicoI18n.IdiomasSuportados[c]),
            ServicoI18n.IdiomasSuportados.GetValueOrDefault(ServicoI18n.ObterIdioma(), "Português (Brasil)"),
            largura: 195);
        _cmbIdioma.SelectionChanged += (_, _) => AoSelecionarIdioma();
        DockPanel.SetDock(_cmbIdioma, Dock.Right);
        dockIdioma.Children.Add(_cmbIdioma);
        stack.Children.Add(FabricaControlesUi.CriarCard(dockIdioma));

        var provStack = new StackPanel { Spacing = 6 };
        var provTopo = new DockPanel { LastChildFill = false };
        _lblProvedorTit = FabricaControlesUi.CriarLabel(ServicoI18n.T("lbl_provedor_traducao"));
        DockPanel.SetDock(_lblProvedorTit, Dock.Left);
        provTopo.Children.Add(_lblProvedorTit);

        _cmbProvedor = FabricaControlesUi.CriarComboBox([], null, 230);
        _cmbProvedor.SelectionChanged += (_, _) => AoSelecionarProvedor();
        DockPanel.SetDock(_cmbProvedor, Dock.Right);
        provTopo.Children.Add(_cmbProvedor);
        provStack.Children.Add(provTopo);

        var provStatus = new DockPanel { LastChildFill = true };
        _btnAbrirEnv = FabricaControlesUi.CriarBotao(
            ServicoI18n.T("btn_abrir_pasta_env"),
            EstiloBotao.Secundario,
            altura: 26,
            larguraMinima: 120,
            aoClicar: () => DependenciasDesktopContext.AbrirPastaNoSistema(_ctx.DiretorioBase));
        DockPanel.SetDock(_btnAbrirEnv, Dock.Right);
        provStatus.Children.Add(_btnAbrirEnv);

        _lblStatusProvedor = FabricaControlesUi.CriarLabel(string.Empty, 10, tokenCor: "texto_secundario");
        provStatus.Children.Add(_lblStatusProvedor);
        provStack.Children.Add(provStatus);
        stack.Children.Add(FabricaControlesUi.CriarCard(provStack));

        _swSom = FabricaControlesUi.CriarSwitch(ServicoI18n.T("sw_som_notif"), prefs.TocarSom,
            v => _ctx.PreferenciasRepo.Atualizar(p => p.TocarSom = v));
        _swPasta = FabricaControlesUi.CriarSwitch(ServicoI18n.T("sw_abrir_pasta"), prefs.AbrirPastaAoConcluir,
            v => _ctx.PreferenciasRepo.Atualizar(p => p.AbrirPastaAoConcluir = v));
        _swAnilist = FabricaControlesUi.CriarSwitch(ServicoI18n.T("sw_auto_anilist"), prefs.AutoAlimentarAnilist,
            v => _ctx.PreferenciasRepo.Atualizar(p => p.AutoAlimentarAnilist = v));
        _swAtualizacoes = FabricaControlesUi.CriarSwitch(ServicoI18n.T("sw_verificar_atualizacoes"), prefs.VerificarAtualizacoesAoIniciar,
            v => _ctx.PreferenciasRepo.Atualizar(p => p.VerificarAtualizacoesAoIniciar = v));

        stack.Children.Add(_swSom);
        stack.Children.Add(_swPasta);
        stack.Children.Add(_swAnilist);
        stack.Children.Add(_swAtualizacoes);

        _lblSecIa = FabricaControlesUi.CriarLabelSecao(ServicoI18n.T("sec_ia_whisper"));
        stack.Children.Add(_lblSecIa);

        _painelWhisper = new PainelSeletorWhisper(_ctx);
        stack.Children.Add(_painelWhisper);

        _swForcarWhisper = FabricaControlesUi.CriarSwitch(ServicoI18n.T("sw_forcar_transcricao"), prefs.ForcarTranscricao,
            v => _ctx.PreferenciasRepo.Atualizar(p => p.ForcarTranscricao = v));
        stack.Children.Add(_swForcarWhisper);

        Content = stack;
        PopularProvedores(prefs.ProvedorTraducao);
        AtualizarStatusProvedor(prefs.ProvedorTraducao);
    }

    public void RedefinirTextos()
    {
        var prefs = _ctx.PreferenciasRepo.Carregar();
        _lblSecPref.Text = ServicoI18n.T("sec_preferencias");
        _lblIdiomaTit.Text = ServicoI18n.T("lbl_idioma_app");
        _lblProvedorTit.Text = ServicoI18n.T("lbl_provedor_traducao");
        _btnAbrirEnv.Content = ServicoI18n.T("btn_abrir_pasta_env");
        PopularProvedores(prefs.ProvedorTraducao);
        AtualizarStatusProvedor(prefs.ProvedorTraducao);

        _swSom.Content = ServicoI18n.T("sw_som_notif");
        _swPasta.Content = ServicoI18n.T("sw_abrir_pasta");
        _swAnilist.Content = ServicoI18n.T("sw_auto_anilist");
        _swAtualizacoes.Content = ServicoI18n.T("sw_verificar_atualizacoes");
        _lblSecIa.Text = ServicoI18n.T("sec_ia_whisper");
        _painelWhisper.RedefinirTextos();
        _swForcarWhisper.Content = ServicoI18n.T("sw_forcar_transcricao");
    }

    private void PopularProvedores(string chaveAtiva)
    {
        _atualizando = true;
        try
        {
            _cmbProvedor.Items.Clear();
            string? sel = null;
            foreach (var (chave, chaveI18n) in Provedores)
            {
                var rotulo = ServicoI18n.T(chaveI18n);
                _cmbProvedor.Items.Add(rotulo);
                if (string.Equals(chave, chaveAtiva, StringComparison.OrdinalIgnoreCase))
                    sel = rotulo;
            }
            _cmbProvedor.SelectedItem = sel ?? _cmbProvedor.Items.FirstOrDefault();
        }
        finally
        {
            _atualizando = false;
        }
    }

    private void AoSelecionarIdioma()
    {
        if (_atualizando || _cmbIdioma.SelectedItem is not string rotulo)
            return;

        var codigo = ServicoI18n.OrdemIdiomas.FirstOrDefault(c => ServicoI18n.IdiomasSuportados[c] == rotulo);
        if (codigo is null)
            return;

        ServicoI18n.DefinirIdioma(codigo, c => _ctx.PreferenciasRepo.Atualizar(p => p.IdiomaApp = c));
        _aoAlterarIdioma(codigo);
    }

    private void AoSelecionarProvedor()
    {
        if (_atualizando || _cmbProvedor.SelectedItem is not string rotulo)
            return;

        var chave = Provedores.FirstOrDefault(p => ServicoI18n.T(p.ChaveI18n) == rotulo).Chave ?? "google";
        _ctx.PreferenciasRepo.Atualizar(p => p.ProvedorTraducao = chave);
        AtualizarStatusProvedor(chave);
    }

    private void AtualizarStatusProvedor(string provedor)
    {
        var (ok, detalhe) = ConfiguracaoAmbienteSegura.StatusCredenciaisProvedor(provedor, _ctx.DiretorioBase);
        if (string.Equals(provedor, "google", StringComparison.OrdinalIgnoreCase))
        {
            _lblStatusProvedor.Text = ServicoI18n.T("lbl_provedor_status_gratuito");
            _lblStatusProvedor.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueVerde);
        }
        else if (ok)
        {
            _lblStatusProvedor.Text = ServicoI18n.Formatar("lbl_provedor_status_ok", detalhe);
            _lblStatusProvedor.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueVerde);
        }
        else
        {
            _lblStatusProvedor.Text = ServicoI18n.Formatar("lbl_provedor_status_ausente", detalhe);
            _lblStatusProvedor.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueVermelho);
        }
    }
}
