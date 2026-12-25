using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Tdl.Adapters.Media.Whisper;
using Tdl.Desktop.Components;
using Tdl.Desktop.Themes;
using Tdl.Desktop.Threading;
using Tdl.Domain.Contracts;
using Tdl.Domain.Localization;
using Tdl.Presentation.Localization;

namespace Tdl.Desktop.Modals;

/// <summary>
/// Card reutilizável para escolha, análise acústica e download de modelos locais Whisperfile.
/// </summary>
public sealed class PainelSeletorWhisper : Border
{
    private readonly DependenciasDesktopContext _ctx;
    private readonly Action? _aoMudarEstado;
    private readonly string? _caminhoArquivoPadrao;
    private readonly TextBlock _lblTitulo;
    private readonly Button _btnAnalisar;
    private readonly ComboBox _cmbModelo;
    private readonly Button _btnBaixar;
    private readonly ProgressBar _barraProgresso;
    private readonly TextBlock _lblDiagnostico;
    private readonly TextBlock _lblStatus;
    private readonly PainelGpuWhisper _painelGpu;

    private readonly Dictionary<string, string> _mapaRotuloParaId = new(StringComparer.Ordinal);
    private CancellationTokenSource? _ctsDownload;
    private bool _baixando;
    private bool _analisando;
    private bool _atualizandoCombo;

    public string ModeloSelecionado =>
        _cmbModelo.SelectedItem is string rotulo && _mapaRotuloParaId.TryGetValue(rotulo, out var id)
            ? id
            : _ctx.PreferenciasRepo.Carregar().ModeloWhisper;

    public bool EstaInstalado => _ctx.RepoModelosWhisper.EstaModeloInstalado(ModeloSelecionado);

    public PainelSeletorWhisper(
        DependenciasDesktopContext ctx,
        Action? aoMudarEstado = null,
        string? caminhoArquivoPadrao = null)
    {
        _ctx = ctx;
        _aoMudarEstado = aoMudarEstado;
        _caminhoArquivoPadrao = caminhoArquivoPadrao;

        var p = ThemeManager.PaletaAtual;
        Background = ThemeManager.BrushDe(p.BgCard);
        BorderBrush = ThemeManager.BrushDe(p.BordaCard);
        BorderThickness = new Thickness(p.BordaLargura);
        CornerRadius = new CornerRadius(p.RaioCard);
        Padding = new Thickness(12, 10);

        var stack = new StackPanel { Spacing = 6 };

        var topo = new DockPanel { LastChildFill = false };
        _lblTitulo = FabricaControlesUi.CriarLabel(ServicoI18n.T("lbl_modelo_whisper"), 11, negrito: true);
        DockPanel.SetDock(_lblTitulo, Dock.Left);
        topo.Children.Add(_lblTitulo);

        _btnAnalisar = FabricaControlesUi.CriarBotao(
            ServicoI18n.T("btn_analisar_video_whisper"),
            EstiloBotao.Secundario,
            altura: 24,
            aoClicar: () =>
            {
                if (!string.IsNullOrWhiteSpace(_caminhoArquivoPadrao) && File.Exists(_caminhoArquivoPadrao))
                    ExecutarAnalise(_caminhoArquivoPadrao);
            });
        _btnAnalisar.FontSize = 10;
        _btnAnalisar.IsVisible = !string.IsNullOrWhiteSpace(_caminhoArquivoPadrao);
        DockPanel.SetDock(_btnAnalisar, Dock.Right);
        topo.Children.Add(_btnAnalisar);
        stack.Children.Add(topo);

        var linhaModelo = new DockPanel { LastChildFill = true };
        _btnBaixar = FabricaControlesUi.CriarBotao(ServicoI18n.T("btn_baixar_modelo"), EstiloBotao.Primario, 30, 140, () => IniciarDownload());
        _btnBaixar.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(_btnBaixar, Dock.Right);
        linhaModelo.Children.Add(_btnBaixar);

        _cmbModelo = FabricaControlesUi.CriarComboBox([], null, 200);
        _cmbModelo.Height = 30;
        _cmbModelo.SelectionChanged += (_, _) => AoSelecionarModelo();
        linhaModelo.Children.Add(_cmbModelo);
        stack.Children.Add(linhaModelo);

        _barraProgresso = new ProgressBar
        {
            Height = 4,
            Minimum = 0,
            Maximum = 1,
            Value = 0,
            IsVisible = false,
            Background = ThemeManager.BrushDe(p.ProgressbarBg),
            Foreground = ThemeManager.BrushDe(p.DestaqueAzul),
        };
        stack.Children.Add(_barraProgresso);

        _lblDiagnostico = FabricaControlesUi.CriarLabel(string.Empty, 10);
        _lblDiagnostico.IsVisible = false;
        stack.Children.Add(_lblDiagnostico);

        _lblStatus = FabricaControlesUi.CriarLabel(string.Empty, 10, negrito: true, tokenCor: "texto_secundario");
        stack.Children.Add(_lblStatus);

        _painelGpu = new PainelGpuWhisper(_ctx, () => ModeloSelecionado, _aoMudarEstado);
        stack.Children.Add(_painelGpu);

        Child = stack;
        AtualizarOpcoes();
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
        _painelGpu.CancelarDownload();
    }

    public void AtualizarOpcoes()
    {
        _atualizandoCombo = true;
        try
        {
            _mapaRotuloParaId.Clear();
            _cmbModelo.Items.Clear();

            var preferido = _ctx.PreferenciasRepo.Carregar().ModeloWhisper;
            string? rotuloPreferido = null;

            foreach (var info in RepositorioModelosWhisper.CatalogoModelos)
            {
                var idMod = info.Id;
                var instalado = _ctx.RepoModelosWhisper.EstaModeloInstalado(idMod);
                var badge = ServicoI18n.T(instalado ? "badge_instalado" : "badge_nao_baixado");
                var rotulo = $"[{badge}] {ServicoI18n.T(info.ChaveNomeI18n)}";
                _mapaRotuloParaId[rotulo] = idMod;
                _cmbModelo.Items.Add(rotulo);
                if (string.Equals(idMod, preferido, StringComparison.OrdinalIgnoreCase))
                    rotuloPreferido = rotulo;
            }

            _cmbModelo.SelectedItem = rotuloPreferido ?? _cmbModelo.Items.FirstOrDefault();
            AtualizarEstadoVisual();
        }
        finally
        {
            _atualizandoCombo = false;
        }
    }

    public void ExecutarAnalise(string caminhoArquivo)
    {
        if (_analisando || _baixando)
            return;

        _analisando = true;
        _btnAnalisar.IsEnabled = false;
        _lblDiagnostico.Text = ServicoI18n.T("lbl_analisando_video_whisper");
        _lblDiagnostico.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueAzul);
        _lblDiagnostico.IsVisible = true;

        _ = Task.Run(() =>
        {
            var diag = _ctx.AnalisadorWhisper.AnalisarArquivo(caminhoArquivo);
            SincronizadorDialogoUi.Despachar(() =>
            {
                _analisando = false;
                _btnAnalisar.IsEnabled = true;
                ExibirDiagnostico(caminhoArquivo, diag);
            });
        });
    }

    public void IniciarDownload(Action<bool>? aoConcluir = null)
    {
        if (_baixando)
            return;

        var idMod = ModeloSelecionado;
        _baixando = true;
        _ctsDownload?.Dispose();
        _ctsDownload = new CancellationTokenSource();
        var ct = _ctsDownload.Token;

        _cmbModelo.IsEnabled = false;
        _btnBaixar.IsEnabled = false;
        _barraProgresso.Value = 0;
        _barraProgresso.IsVisible = true;

        _ = Task.Run(async () =>
        {
            try
            {
                await _ctx.RepoModelosWhisper.BaixarModeloAsync(
                    idMod,
                    progressoCb: (b, t) =>
                    {
                        var frac = Math.Clamp((double)b / Math.Max(1L, t), 0.0, 1.0);
                        var msg = ServicoI18n.Formatar("lbl_baixando_modelo", idMod.ToUpperInvariant(), (int)(frac * 100), b / 1048576.0, t / 1048576.0);
                        SincronizadorDialogoUi.Despachar(() =>
                        {
                            _barraProgresso.Value = frac;
                            _lblStatus.Text = msg;
                            _lblStatus.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueAzul);
                        });
                    },
                    ct: ct).ConfigureAwait(false);

                SincronizadorDialogoUi.Despachar(() =>
                {
                    _baixando = false;
                    _barraProgresso.IsVisible = false;
                    _cmbModelo.IsEnabled = true;
                    _ctx.PreferenciasRepo.Atualizar(p => p.ModeloWhisper = idMod);
                    AtualizarOpcoes();
                    _aoMudarEstado?.Invoke();
                    aoConcluir?.Invoke(true);
                });
            }
            catch (Exception ex)
            {
                var curto = ex.Message.Length > 60 ? ex.Message[..60] : ex.Message;
                SincronizadorDialogoUi.Despachar(() =>
                {
                    _baixando = false;
                    _barraProgresso.IsVisible = false;
                    _cmbModelo.IsEnabled = true;
                    _btnBaixar.IsEnabled = true;
                    _lblStatus.Text = ServicoI18n.Formatar("lbl_download_erro", curto);
                    _lblStatus.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueVermelho);
                    aoConcluir?.Invoke(false);
                });
            }
        }, ct);
    }

    public void RedefinirTextos()
    {
        _lblTitulo.Text = ServicoI18n.T("lbl_modelo_whisper");
        _btnAnalisar.Content = ServicoI18n.T("btn_analisar_video_whisper");
        AtualizarOpcoes();
        _painelGpu.RedefinirTextos();
    }

    private void AoSelecionarModelo()
    {
        if (_atualizandoCombo)
            return;

        var idMod = ModeloSelecionado;
        _ctx.PreferenciasRepo.Atualizar(p => p.ModeloWhisper = idMod);
        AtualizarEstadoVisual();
        _painelGpu.AtualizarEstadoVisual();
        _aoMudarEstado?.Invoke();
    }

    private void AtualizarEstadoVisual()
    {
        if (_baixando)
            return;

        var idMod = ModeloSelecionado;
        if (_ctx.RepoModelosWhisper.EstaModeloInstalado(idMod))
        {
            _btnBaixar.Content = ServicoI18n.T("btn_modelo_instalado");
            _btnBaixar.IsEnabled = false;
            FabricaControlesUi.ReaplicarBotao(_btnBaixar, EstiloBotao.Verde);
            _lblStatus.Text = ServicoI18n.Formatar("lbl_download_concluido", idMod.ToUpperInvariant());
            _lblStatus.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.DestaqueVerde);
        }
        else
        {
            _btnBaixar.Content = ServicoI18n.T("btn_baixar_modelo");
            _btnBaixar.IsEnabled = true;
            FabricaControlesUi.ReaplicarBotao(_btnBaixar, EstiloBotao.Primario);
            _lblStatus.Text = ServicoI18n.T("lbl_whisper_ausente");
            _lblStatus.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.TextoSecundario);
        }
    }

    private void ExibirDiagnostico(string caminhoArquivo, DiagnosticoAudioWhisper diag)
    {
        var nomeCurto = Path.GetFileName(caminhoArquivo);
        if (nomeCurto.Length > 28)
            nomeCurto = nomeCurto[..25] + "...";

        var duracao = FormatarDuracao(diag.DuracaoSegundos);
        var idiomaFmt = Idiomas.RotularOrigem(diag.IdiomaAudio, ServicoI18n.ObterIdioma());
        var perfil = ServicoI18n.T(diag.PossuiFundoMusical ? "diag_perfil_musica" : "diag_perfil_voz_limpa");
        var linhas = new List<string>
        {
            ServicoI18n.Formatar("diag_resumo_cabecalho", nomeCurto, duracao, idiomaFmt, perfil, diag.RamLivreGb),
            ServicoI18n.T(diag.ChaveMotivo),
        };
        if (!string.IsNullOrWhiteSpace(diag.GpuNome))
            linhas.Add(ServicoI18n.Formatar("diag_resumo_gpu", diag.GpuNome, diag.VramLivreMb));

        _lblDiagnostico.Text = string.Join('\n', linhas);
        _lblDiagnostico.Foreground = ThemeManager.BrushDe(ThemeManager.PaletaAtual.TextoPrincipal);

        _ctx.PreferenciasRepo.Atualizar(p => p.ModeloWhisper = diag.ModeloRecomendado);
        AtualizarOpcoes();
        _painelGpu.AtualizarEstadoVisual();
        _aoMudarEstado?.Invoke();
    }

    private static string FormatarDuracao(double segundos)
    {
        if (segundos <= 0)
            return "--:--";
        var ts = TimeSpan.FromSeconds(Math.Round(segundos));
        return ts.TotalHours >= 1 ? ts.ToString(@"hh\:mm\:ss") : ts.ToString(@"mm\:ss");
    }
}
