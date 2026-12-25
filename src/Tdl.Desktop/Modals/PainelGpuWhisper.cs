using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Desktop.Threading;
using Tdl.Domain.Contracts;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Presenters;

namespace Tdl.Desktop.Modals;

/// <summary>
/// Subpainel modular para seleção de aceleração (Auto/GPU/CPU) e download sob demanda do runtime Vulkan.
/// </summary>
public sealed class PainelGpuWhisper : StackPanel
{
    private static readonly (string Chave, string ChaveI18n)[] Modos =
    [
        ("auto", "opt_whisper_acc_auto"),
        ("gpu", "opt_whisper_acc_gpu"),
        ("cpu", "opt_whisper_acc_cpu"),
    ];

    private readonly DependenciasDesktopContext _ctx;
    private readonly Func<string> _obterModelo;
    private readonly Action? _aoMudarEstado;
    private readonly TextBlock _lblAceleracao;
    private readonly ComboBox _cmbAceleracao;
    private readonly TextBlock _lblGpuStatus;
    private readonly Button _btnBaixarRuntime;
    private readonly ProgressBar _barraRuntime;

    private InfoGpu? _infoGpu;
    private CancellationTokenSource? _ctsDownload;
    private bool _baixandoRuntime;
    private bool _destruido;
    private bool _atualizandoCombo;

    public PainelGpuWhisper(DependenciasDesktopContext ctx, Func<string> obterModelo, Action? aoMudarEstado = null)
    {
        _ctx = ctx;
        _obterModelo = obterModelo;
        _aoMudarEstado = aoMudarEstado;
        Spacing = 4;

        var linhaModo = new DockPanel { LastChildFill = false };
        _lblAceleracao = FabricaControlesUi.CriarLabel(ServicoI18n.T("lbl_aceleracao_whisper"), 10, tokenCor: "texto_secundario");
        DockPanel.SetDock(_lblAceleracao, Dock.Left);
        linhaModo.Children.Add(_lblAceleracao);

        _cmbAceleracao = FabricaControlesUi.CriarComboBox([], null, 190);
        _cmbAceleracao.Height = 24;
        _cmbAceleracao.FontSize = 10;
        _cmbAceleracao.SelectionChanged += (_, _) => AoSelecionarModo();
        DockPanel.SetDock(_cmbAceleracao, Dock.Right);
        linhaModo.Children.Add(_cmbAceleracao);
        Children.Add(linhaModo);

        var linhaStatus = new DockPanel { LastChildFill = true };
        _btnBaixarRuntime = FabricaControlesUi.CriarBotao(
            ServicoI18n.T("btn_baixar_runtime_gpu"),
            EstiloBotao.Primario,
            altura: 24,
            larguraMinima: 150,
            aoClicar: IniciarDownloadRuntime);
        _btnBaixarRuntime.FontSize = 10;
        _btnBaixarRuntime.IsVisible = false;
        _btnBaixarRuntime.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(_btnBaixarRuntime, Dock.Right);
        linhaStatus.Children.Add(_btnBaixarRuntime);

        _lblGpuStatus = FabricaControlesUi.CriarLabel(ServicoI18n.T("lbl_gpu_detectando"), 10, tokenCor: "texto_secundario");
        linhaStatus.Children.Add(_lblGpuStatus);
        Children.Add(linhaStatus);

        _barraRuntime = new ProgressBar
        {
            Height = 4,
            Minimum = 0,
            Maximum = 1,
            Value = 0,
            IsVisible = false,
            Background = ThemeManager.BrushDe(ThemeManager.PaletaAtual.ProgressbarBg),
            Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueAzul),
        };
        Children.Add(_barraRuntime);

        PopularCombo();
        DetachedFromVisualTree += (_, _) =>
        {
            _destruido = true;
            CancelarDownload();
        };
        AtualizarTelemetriaAsync();
    }

    public void CancelarDownload()
    {
        try
        {
            _ctsDownload?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void AtualizarTelemetriaAsync()
    {
        if (_destruido)
            return;

        _ = Task.Run(() =>
        {
            if (_destruido)
                return;
            var info = _ctx.DetectorGpu.Detectar();
            if (_destruido)
                return;
            SincronizadorDialogoUi.Despachar(() =>
            {
                if (_destruido)
                    return;
                _infoGpu = info;
                AtualizarEstadoVisual();
            });
        });
    }

    public void AtualizarEstadoVisual()
    {
        if (_baixandoRuntime || _infoGpu is null)
            return;

        var prefs = _ctx.PreferenciasRepo.Carregar();
        var runtimeOk = _ctx.RepoRuntimeGpu.EstaRuntimeInstalado(prefs.BackendGpuWhisper);
        var estado = WhisperGpuPresenter.Avaliar(_obterModelo(), prefs.AceleracaoWhisper, _infoGpu, runtimeOk);

        _lblGpuStatus.Text = ServicoI18n.Formatar(estado.ChaveStatus, estado.ArgsStatus);
        _lblGpuStatus.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.ObterCorPorToken(estado.TokenCor));
        _btnBaixarRuntime.IsVisible = estado.ExibirBotaoRuntime;
    }

    public void RedefinirTextos()
    {
        _lblAceleracao.Text = ServicoI18n.T("lbl_aceleracao_whisper");
        _btnBaixarRuntime.Content = ServicoI18n.T("btn_baixar_runtime_gpu");
        PopularCombo();
        AtualizarEstadoVisual();
    }

    private void PopularCombo()
    {
        _atualizandoCombo = true;
        try
        {
            var modoAtual = _ctx.PreferenciasRepo.Carregar().AceleracaoWhisper;
            _cmbAceleracao.Items.Clear();
            string? selecionado = null;
            foreach (var (chave, chaveI18n) in Modos)
            {
                var rotulo = ServicoI18n.T(chaveI18n);
                _cmbAceleracao.Items.Add(rotulo);
                if (string.Equals(chave, modoAtual, StringComparison.OrdinalIgnoreCase))
                    selecionado = rotulo;
            }
            _cmbAceleracao.SelectedItem = selecionado ?? _cmbAceleracao.Items.FirstOrDefault();
        }
        finally
        {
            _atualizandoCombo = false;
        }
    }

    private void AoSelecionarModo()
    {
        if (_atualizandoCombo || _cmbAceleracao.SelectedItem is not string rotulo)
            return;

        var chave = Modos.FirstOrDefault(m => ServicoI18n.T(m.ChaveI18n) == rotulo).Chave ?? "auto";
        _ctx.PreferenciasRepo.Atualizar(p => p.AceleracaoWhisper = chave);
        AtualizarEstadoVisual();
        _aoMudarEstado?.Invoke();
    }

    private void IniciarDownloadRuntime()
    {
        if (_baixandoRuntime)
            return;

        _baixandoRuntime = true;
        _ctsDownload?.Dispose();
        _ctsDownload = new CancellationTokenSource();
        var ct = _ctsDownload.Token;

        _btnBaixarRuntime.IsEnabled = false;
        _cmbAceleracao.IsEnabled = false;
        _barraRuntime.Value = 0;
        _barraRuntime.IsVisible = true;

        _ = Task.Run(async () =>
        {
            try
            {
                await _ctx.RepoRuntimeGpu.BaixarRuntimeGpuAsync(
                    "vulkan",
                    progressoCb: (b, t) =>
                    {
                        var frac = Math.Clamp((double)b / Math.Max(1L, t), 0.0, 1.0);
                        var msg = ServicoI18n.Formatar("lbl_baixando_runtime_gpu", (int)(frac * 100), b / 1048576.0, t / 1048576.0);
                        SincronizadorDialogoUi.Despachar(() =>
                        {
                            if (_destruido)
                                return;
                            _barraRuntime.Value = frac;
                            _lblGpuStatus.Text = msg;
                            _lblGpuStatus.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueAzul);
                        });
                    },
                    ct: ct).ConfigureAwait(false);

                SincronizadorDialogoUi.Despachar(() =>
                {
                    _baixandoRuntime = false;
                    if (_destruido)
                        return;
                    _barraRuntime.IsVisible = false;
                    _cmbAceleracao.IsEnabled = true;
                    _btnBaixarRuntime.IsEnabled = true;
                    AtualizarEstadoVisual();
                    _aoMudarEstado?.Invoke();
                });
            }
            catch (Exception exc)
            {
                var (chave, args) = WhisperGpuPresenter.ResolverErroDownload(exc);
                SincronizadorDialogoUi.Despachar(() =>
                {
                    _baixandoRuntime = false;
                    if (_destruido)
                        return;
                    _barraRuntime.IsVisible = false;
                    _cmbAceleracao.IsEnabled = true;
                    _btnBaixarRuntime.IsEnabled = true;
                    _lblGpuStatus.Text = ServicoI18n.Formatar(chave, args);
                    _lblGpuStatus.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueVermelho);
                });
            }
        }, ct);
    }
}
