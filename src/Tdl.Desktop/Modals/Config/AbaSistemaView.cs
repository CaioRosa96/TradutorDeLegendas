using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Presentation.Localization;

namespace Tdl.Desktop.Modals.Config;

/// <summary>
/// Aba Sistema do modal de configurações (MKVToolNix, conflitos, formato de vídeo e cache SQLite).
/// </summary>
public sealed class AbaSistemaView : StackPanel
{
    private static readonly (string Chave, string ChaveI18n)[] Politicas =
    [
        ("perguntar", "opt_perguntar"),
        ("sobrescrever", "opt_sobrescrever"),
        ("pular", "opt_pular"),
    ];

    private static readonly (string Chave, string ChaveI18n)[] Formatos =
    [
        ("perguntar", "opt_formato_perguntar"),
        ("converter_mkv", "opt_formato_mkv"),
        ("manter_original", "opt_formato_original"),
    ];

    private readonly Window _modalPai;
    private readonly DependenciasDesktopContext _ctx;
    private readonly TextBlock _lblSecSis;
    private readonly TextBlock _lblMkvStatus;
    private readonly Button _btnMkvPasta;
    private readonly Button _btnMkvConfig;
    private readonly TextBlock _lblConflitoTit;
    private readonly ComboBox _cmbPolitica;
    private readonly TextBlock _lblFormatoTit;
    private readonly ComboBox _cmbFormato;
    private readonly TextBlock _lblCacheInfo;
    private readonly Button _btnLimparCache;
    private bool _atualizando;

    public AbaSistemaView(Window modalPai, DependenciasDesktopContext ctx)
    {
        _modalPai = modalPai;
        _ctx = ctx;
        Spacing = 8;
        Margin = new Thickness(12, 8);

        var prefs = _ctx.PreferenciasRepo.Carregar();

        _lblSecSis = FabricaControlesUi.CriarLabelSecao(ServicoI18n.T("sec_sistema"));
        Children.Add(_lblSecSis);

        var mkvDock = new DockPanel { LastChildFill = true };
        var mkvBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        _btnMkvPasta = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_mkv_alterar_pasta"), EstiloBotao.Secundario, 28, null, () => _ = SelecionarPastaMkvAsync());
        _btnMkvConfig = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_mkv_configurar"), EstiloBotao.Primario, 28, null, () => _ = AbrirModalDependenciasAsync());
        mkvBtns.Children.Add(_btnMkvPasta);
        mkvBtns.Children.Add(_btnMkvConfig);
        DockPanel.SetDock(mkvBtns, Dock.Right);
        mkvDock.Children.Add(mkvBtns);

        _lblMkvStatus = FabricaControlesUi.CriarLabel(string.Empty, 11);
        _lblMkvStatus.Margin = new Thickness(0, 0, 8, 0);
        mkvDock.Children.Add(_lblMkvStatus);
        Children.Add(FabricaControlesUi.CriarCard(mkvDock));

        var polDock = new DockPanel { LastChildFill = false };
        _lblConflitoTit = FabricaControlesUi.CriarLabel(ServicoI18n.T("lbl_conflito"));
        DockPanel.SetDock(_lblConflitoTit, Dock.Left);
        polDock.Children.Add(_lblConflitoTit);
        _cmbPolitica = FabricaControlesUi.CriarComboBox([], null, 210);
        _cmbPolitica.SelectionChanged += (_, _) => AoAlterarPolitica();
        DockPanel.SetDock(_cmbPolitica, Dock.Right);
        polDock.Children.Add(_cmbPolitica);
        Children.Add(FabricaControlesUi.CriarCard(polDock));

        var fmtDock = new DockPanel { LastChildFill = false };
        _lblFormatoTit = FabricaControlesUi.CriarLabel(ServicoI18n.T("lbl_formato_saida_video"));
        DockPanel.SetDock(_lblFormatoTit, Dock.Left);
        fmtDock.Children.Add(_lblFormatoTit);
        _cmbFormato = FabricaControlesUi.CriarComboBox([], null, 230);
        _cmbFormato.SelectionChanged += (_, _) => AoAlterarFormato();
        DockPanel.SetDock(_cmbFormato, Dock.Right);
        fmtDock.Children.Add(_cmbFormato);
        Children.Add(FabricaControlesUi.CriarCard(fmtDock));

        var cacheDock = new DockPanel { LastChildFill = true };
        _btnLimparCache = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_limpar_cache"), EstiloBotao.Perigo, 30, 125, () => _ = ConfirmarLimpezaCacheAsync());
        DockPanel.SetDock(_btnLimparCache, Dock.Right);
        cacheDock.Children.Add(_btnLimparCache);

        _lblCacheInfo = FabricaControlesUi.CriarLabel(ObterTextoCache(), 11);
        cacheDock.Children.Add(_lblCacheInfo);
        Children.Add(FabricaControlesUi.CriarCard(cacheDock, new Thickness(12, 10)));

        AtualizarStatusMkv();
        PopularCombo(_cmbPolitica, Politicas, prefs.PoliticaSobrescrita);
        PopularCombo(_cmbFormato, Formatos, prefs.FormatoSaidaVideo);
    }

    public void RedefinirTextos()
    {
        var prefs = _ctx.PreferenciasRepo.Carregar();
        _lblSecSis.Text = ServicoI18n.T("sec_sistema");
        AtualizarStatusMkv();
        _btnMkvPasta.Content = ServicoI18n.T("btn_mkv_alterar_pasta");
        _btnMkvConfig.Content = ServicoI18n.T("btn_mkv_configurar");

        _lblConflitoTit.Text = ServicoI18n.T("lbl_conflito");
        PopularCombo(_cmbPolitica, Politicas, prefs.PoliticaSobrescrita);

        _lblFormatoTit.Text = ServicoI18n.T("lbl_formato_saida_video");
        PopularCombo(_cmbFormato, Formatos, prefs.FormatoSaidaVideo);

        _lblCacheInfo.Text = ObterTextoCache();
        _btnLimparCache.Content = ServicoI18n.T("btn_limpar_cache");
    }

    private void AtualizarStatusMkv()
    {
        var ok = _ctx.ManipuladorMidia.DependenciasDisponiveis();
        _lblMkvStatus.Text = ok
            ? ServicoI18n.Formatar("lbl_mkv_status_ok", _ctx.ManipuladorMidia.ObterCaminhoMkvToolNix() ?? string.Empty)
            : ServicoI18n.T("lbl_mkv_status_ausente");
        _lblMkvStatus.Foreground = ThemeManager.BrushDe(
            ok ? ThemeManager.PaletaAtual.DestaqueVerde : ThemeManager.PaletaAtual.DestaqueVermelho);
    }

    private string ObterTextoCache()
    {
        var total = _ctx.CacheRepo.ContarTraducoes();
        var kb = _ctx.CacheRepo.ObterTamanhoBytes() / 1024.0;
        var corpo = ServicoI18n.Formatar("lbl_traducoes_salvas", total, kb);
        return $"{ServicoI18n.T("lbl_cache_banco")}\n{corpo}";
    }

    private void PopularCombo(ComboBox cmb, (string Chave, string ChaveI18n)[] itens, string ativo)
    {
        _atualizando = true;
        try
        {
            cmb.Items.Clear();
            string? sel = null;
            foreach (var (chave, chaveI18n) in itens)
            {
                var rotulo = ServicoI18n.T(chaveI18n);
                cmb.Items.Add(rotulo);
                if (string.Equals(chave, ativo, StringComparison.OrdinalIgnoreCase))
                    sel = rotulo;
            }
            cmb.SelectedItem = sel ?? cmb.Items.FirstOrDefault();
        }
        finally
        {
            _atualizando = false;
        }
    }

    private void AoAlterarPolitica()
    {
        if (_atualizando || _cmbPolitica.SelectedItem is not string rotulo)
            return;
        var chave = Politicas.FirstOrDefault(p => ServicoI18n.T(p.ChaveI18n) == rotulo).Chave ?? "perguntar";
        _ctx.PreferenciasRepo.Atualizar(p => p.PoliticaSobrescrita = chave);
    }

    private void AoAlterarFormato()
    {
        if (_atualizando || _cmbFormato.SelectedItem is not string rotulo)
            return;
        var chave = Formatos.FirstOrDefault(f => ServicoI18n.T(f.ChaveI18n) == rotulo).Chave ?? "perguntar";
        _ctx.PreferenciasRepo.Atualizar(p => p.FormatoSaidaVideo = chave);
    }

    private async Task SelecionarPastaMkvAsync()
    {
        var pastas = await _modalPai.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = ServicoI18n.T("btn_dep_outra_pasta"),
            AllowMultiple = false,
        });
        var pasta = pastas.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(pasta))
            return;

        var (ok, _) = _ctx.InstaladorDependencias.DefinirPastaExistente(pasta);
        if (!ok)
            await DialogoMensagemWindow.ExibirAvisoAsync(_modalPai, ServicoI18n.T("aviso_titulo"), ServicoI18n.T("lbl_dep_pasta_invalida"));
        AtualizarStatusMkv();
    }

    private async Task AbrirModalDependenciasAsync()
    {
        var modal = new ModalDependenciasWindow(_ctx, _ => AtualizarStatusMkv());
        await modal.ShowDialog(_modalPai);
    }

    private async Task ConfirmarLimpezaCacheAsync()
    {
        var confirmado = await DialogoMensagemWindow.PerguntarSimNaoAsync(
            _modalPai,
            ServicoI18n.T("btn_limpar_cache"),
            ServicoI18n.T("msg_confirmar_limpar_cache"));
        if (!confirmado)
            return;

        _ctx.CacheRepo.LimparTudo();
        _lblCacheInfo.Text = ObterTextoCache();
        await DialogoMensagemWindow.ExibirAvisoAsync(_modalPai, "OK", ServicoI18n.T("msg_cache_sucesso"));
    }
}
