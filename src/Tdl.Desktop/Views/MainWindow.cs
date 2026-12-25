using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Tdl.Desktop.Audio;
using Tdl.Desktop.Components;
using Tdl.Desktop.Modals;
using Tdl.Desktop.Themes;
using Tdl.Desktop.Threading;
using Tdl.Domain.Contracts;
using Tdl.Domain.Localization;
using Tdl.Domain.Versioning;
using Tdl.Presentation.Controllers;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Queue;
using Tdl.Presentation.Themes;
using Tdl.Presentation.Updates;

namespace Tdl.Desktop.Views;

/// <summary>
/// Janela principal desktop em Avalonia UI com paridade total ao InterfaceGrafica (v2.14.0).
/// </summary>
public sealed class MainWindow : Window, IVisaoPrincipalPort
{
    private readonly DependenciasDesktopContext _ctx;
    private readonly GerenciadorFila _gerenciadorFila = new();
    private readonly ControladorApp _controller;
    private readonly HeaderView _header;
    private readonly SidebarView _sidebar;
    private readonly PainelFilaView _fila;
    private readonly FooterView _footer;
    private bool _fechandoPorControlador;

    public GerenciadorFila Fila => _gerenciadorFila;
    public HeaderView Header => _header;
    public SidebarView Sidebar => _sidebar;
    public PainelFilaView PainelFila => _fila;
    public FooterView Footer => _footer;

    public MainWindow() : this(new DependenciasDesktopContext())
    {
    }

    public MainWindow(DependenciasDesktopContext ctx)
    {
        _ctx = ctx;
        var prefs = _ctx.PreferenciasRepo.Carregar();

        Title = InfoVersao.TituloJanela(ServicoI18n.T("app_nome"));
        Width = 920;
        Height = 620;
        MinWidth = 840;
        MinHeight = 540;
        Background = ThemeManager.BrushDe(ThemeManager.PaletaAtual.BgJanela);

        _header = new HeaderView(AbrirGrimorio, AbrirSeletorTema, AbrirConfiguracoes);
        _sidebar = new SidebarView(novoDestino => _fila?.AtualizarDestinos(novoDestino));
        _fila = new PainelFilaView(
            () => _ = SelecionarArquivosAsync(),
            LimparFila,
            RemoverArquivo,
            InspecionarIaArquivo);
        _footer = new FooterView(AoClicarIniciar, AoClicarCancelar);

        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);

        DockPanel.SetDock(_footer, Dock.Bottom);
        root.Children.Add(_footer);

        var conteudoGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(8),
        };
        _sidebar.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(_sidebar, 0);
        conteudoGrid.Children.Add(_sidebar);

        Grid.SetColumn(_fila, 1);
        conteudoGrid.Children.Add(_fila);
        root.Children.Add(conteudoGrid);

        Content = root;

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, AoArrastarSobre);
        AddHandler(DragDrop.DropEvent, AoSoltarArquivos);

        var orquestrador = _ctx.CriarOrquestrador();
        var verificarNoInicio = _ctx.VerificarAtualizacoesAoIniciarPermitido && prefs.VerificarAtualizacoesAoIniciar;
        _controller = new ControladorApp(
            this,
            orquestrador,
            _ctx.ManipuladorMidia,
            _ctx.VerificadorAtualizacao,
            verificarNoInicio,
            diretorioApp: _ctx.DiretorioBase);

        Closing += (_, _) =>
        {
            if (!_fechandoPorControlador)
                _controller.CancelarTraducao();
        };

        AplicarTemaNaJanela(CatalogoTemas.ObterPaletaAtiva());
    }

    public int AdicionarArquivosExternos(IEnumerable<string> caminhos)
    {
        var novos = _gerenciadorFila.AdicionarArquivos(caminhos);
        if (novos.Count > 0)
            SincronizarFila();
        return novos.Count;
    }

    public void AplicarTema(string chaveTema)
    {
        ThemeManager.AplicarTema(chaveTema, c => _ctx.PreferenciasRepo.Atualizar(p => p.Tema = c));
        AplicarTemaNaJanela(CatalogoTemas.ObterPaletaAtiva());
    }

    public void AplicarIdioma(string codigoIdioma)
    {
        ServicoI18n.DefinirIdioma(codigoIdioma, c => _ctx.PreferenciasRepo.Atualizar(p => p.IdiomaApp = c));
        Title = InfoVersao.TituloJanela(ServicoI18n.T("app_nome"));
        _header.RedefinirTextos();
        _sidebar.RedefinirTextos();
        _fila.RedefinirTextos(_gerenciadorFila.Count);
        _footer.RedefinirTextos();
    }

    // ── Implementação de IVisaoPrincipalPort / IInteracaoUsuarioPort ────────────

    public void PrepararParaProcessamento()
    {
        _gerenciadorFila.EmExecucao = true;
        _footer.ConfigurarModoExecucao();
        _fila.SetInterativo(false);
    }

    public void AtualizarOpcoesIdioma(IReadOnlyList<string> idiomasDetectados)
    {
        var definidos = idiomasDetectados
            .Where(l => !string.IsNullOrWhiteSpace(l) && !string.Equals(l, "und", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var opcoes = new List<string> { "auto" };
        opcoes.AddRange(definidos);
        foreach (var padrao in Idiomas.OpcoesOrigemPadrao())
        {
            if (!opcoes.Contains(padrao, StringComparer.OrdinalIgnoreCase))
                opcoes.Add(padrao);
        }

        var valorPadrao = definidos.Count == 1 ? definidos[0] : "auto";
        SincronizadorDialogoUi.Despachar(() => _sidebar.AtualizarOpcoesOrigem(opcoes, valorPadrao));
    }

    public void AtualizarCandidatosWhisper(IReadOnlySet<string> semLegenda)
    {
        _gerenciadorFila.DefinirArquivosSemLegenda(semLegenda);
        var modeloPadrao = _ctx.PreferenciasRepo.Carregar().ModeloWhisper;
        SincronizadorDialogoUi.Despachar(() =>
            _fila.AtualizarStatusIa(_gerenciadorFila.ArquivosSemLegenda, _gerenciadorFila.ModelosIaPorArquivo, modeloPadrao));
    }

    public void PerguntarAtualizacao(ResultadoAtualizacao resultado)
    {
        SincronizadorDialogoUi.Despachar(async () =>
        {
            var titulo = ServicoI18n.T("msg_atualizacao_titulo");
            var corpo = ServicoI18n.Formatar("msg_atualizacao_corpo", resultado.VersaoRemota, resultado.VersaoAtual);
            if (!await DialogoMensagemWindow.PerguntarSimNaoAsync(this, titulo, corpo))
                return;

            await ExecutarConfirmacaoAtualizacaoAsync(resultado).ConfigureAwait(false);
        });
    }

    private Task<bool> ExecutarConfirmacaoAtualizacaoAsync(ResultadoAtualizacao resultado)
    {
        if (resultado.PodeAutoAtualizar)
            SincronizadorDialogoUi.Despachar(() => _footer.SetStatus($"Atualizando para {resultado.VersaoRemota}..."));

        return Task.Run(() => VerificadorAtualizacao.ExecutarOuAbrirNavegadorAsync(
            resultado,
            _ctx.DiretorioBase,
            abrirNavegador: url => SincronizadorDialogoUi.Despachar(() => DependenciasDesktopContext.AbrirUrlNoNavegador(url)),
            aoProntoParaReiniciar: FecharJanela,
            aplicador: _ctx.AplicadorAtualizacao,
            usarScriptExterno: true,
            aoProgredir: fracao => SincronizadorDialogoUi.Despachar(() =>
            {
                var pct = (int)Math.Clamp(Math.Round(fracao * 100.0), 0, 100);
                _footer.SetProgresso(pct, 100);
                _footer.SetStatus($"Atualizando para {resultado.VersaoRemota}... {pct}%");
            }),
            aoFalhar: ex =>
            {
                _ctx.Logger.Error($"Falha no auto-update para {resultado.VersaoRemota}; abrindo release no navegador: {ex.Message}");
                SincronizadorDialogoUi.Despachar(() => _footer.SetStatus(ServicoI18n.T("lbl_erro_atualizacao")));
            }));
    }

    public void FecharJanela()
    {
        _fechandoPorControlador = true;
        SincronizadorDialogoUi.Despachar(Close);
    }

    public void Log(string mensagem)
    {
        SincronizadorDialogoUi.Despachar(() =>
        {
            _footer.EscreverLog(mensagem);
            _footer.SetStatus(mensagem);
        });
    }

    public void Progresso(int atual, int total) =>
        SincronizadorDialogoUi.Despachar(() => _footer.SetProgresso(atual, total));

    public bool ConfirmarSobrescrita(string nomesArquivos)
    {
        var politica = _ctx.PreferenciasRepo.Carregar().PoliticaSobrescrita;
        if (politica == "sobrescrever")
            return true;
        if (politica == "pular")
            return false;

        return SincronizadorDialogoUi.ExecutarDialogo(
            () => DialogoMensagemWindow.PerguntarSimNaoAsync(
                this,
                ServicoI18n.T("msg_sobrescrever_titulo"),
                ServicoI18n.Formatar("msg_sobrescrever_corpo", nomesArquivos)),
            valorPadrao: false);
    }

    public string EscolherFormatoSaida(string nomeArquivo, string extensao)
    {
        return SincronizadorDialogoUi.ExecutarDialogo(async () =>
        {
            var converter = await DialogoMensagemWindow.PerguntarSimNaoAsync(
                this,
                ServicoI18n.T("msg_formato_saida_titulo"),
                ServicoI18n.Formatar("msg_formato_saida_corpo", nomeArquivo, extensao.ToUpperInvariant()));
            return converter ? "converter_mkv" : "manter_original";
        }, valorPadrao: "converter_mkv");
    }

    public bool SolicitarDependencias()
    {
        if (_ctx.ManipuladorMidia.DependenciasDisponiveis())
            return true;

        return SincronizadorDialogoUi.ExecutarDialogo(async () =>
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var modal = new ModalDependenciasWindow(_ctx, ok => tcs.TrySetResult(ok));
            await modal.ShowDialog(this);
            return await tcs.Task;
        }, valorPadrao: false);
    }

    public bool AutorizarWhisper(string nomeArquivo)
    {
        var caminhoCompleto = _gerenciadorFila.ResolverCaminhoPorNome(nomeArquivo);
        var modeloGravado = caminhoCompleto is not null ? _gerenciadorFila.ObterModeloWhisper(caminhoCompleto) : null;
        if (!string.IsNullOrWhiteSpace(modeloGravado))
        {
            _ctx.PreferenciasRepo.Atualizar(p => p.ModeloWhisper = modeloGravado);
            return true;
        }

        return SincronizadorDialogoUi.ExecutarDialogo(async () =>
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var modal = new ModalConfirmacaoWhisperWindow(
                _ctx,
                nomeArquivo,
                autorizado =>
                {
                    if (autorizado && caminhoCompleto is not null)
                    {
                        var modeloEscolhido = _ctx.PreferenciasRepo.Carregar().ModeloWhisper;
                        _gerenciadorFila.DefinirModeloWhisper(caminhoCompleto, modeloEscolhido);
                        _fila.AtualizarStatusIa(_gerenciadorFila.ArquivosSemLegenda, _gerenciadorFila.ModelosIaPorArquivo, modeloEscolhido);
                    }
                    tcs.TrySetResult(autorizado);
                },
                caminhoCompleto);
            await modal.ShowDialog(this);
            return await tcs.Task;
        }, valorPadrao: false);
    }

    public void AoConcluir()
    {
        SincronizadorDialogoUi.Despachar(() =>
        {
            _gerenciadorFila.EmExecucao = false;
            _footer.ConfigurarModoPronto(_gerenciadorFila.PossuiItens);
            _fila.SetInterativo(true);
            _footer.SetStatus(ServicoI18n.T("status_concluido"));

            var prefs = _ctx.PreferenciasRepo.Carregar();
            if (prefs.TocarSom)
                SintetizadorSomWav.TocarSomConclusao();

            if (prefs.AbrirPastaAoConcluir && _gerenciadorFila.PossuiItens)
            {
                var pasta = Path.GetDirectoryName(_gerenciadorFila.Arquivos[0]);
                DependenciasDesktopContext.AbrirPastaNoSistema(pasta);
            }
        });
    }

    // ── Ações internas da UI ────────────────────────────────────────────────────

    private void AplicarTemaNaJanela(PaletaTema p)
    {
        Background = ThemeManager.BrushDe(p.BgJanela);
        _header.AplicarTema(p);
        _sidebar.AplicarTema(p);
        _fila.AplicarTema(p);
        _footer.AplicarTema(p);
    }

    private void AbrirGrimorio() => _ = new ModalGrimorioWindow(_ctx).ShowDialog(this);

    private void AbrirSeletorTema() => _ = new ModalTemasWindow(_ctx, _ => AplicarTemaNaJanela(CatalogoTemas.ObterPaletaAtiva())).ShowDialog(this);

    private void AbrirConfiguracoes() => _ = new ModalConfiguracoesWindow(_ctx, AplicarIdioma, FecharJanela).ShowDialog(this);

    private async Task SelecionarArquivosAsync()
    {
        var tipos = new[]
        {
            new FilePickerFileType(ServicoI18n.T("tipo_todos_suportados")) { Patterns = ["*.mkv", "*.mp4", "*.webm", "*.avi", "*.wmv", "*.ass", "*.srt", "*.txt"] },
            new FilePickerFileType(ServicoI18n.T("tipo_video_mkv")) { Patterns = ["*.mkv", "*.mp4", "*.webm", "*.avi", "*.wmv"] },
            new FilePickerFileType(ServicoI18n.T("tipo_legendas")) { Patterns = ["*.ass", "*.srt", "*.txt"] },
        };

        var selecionados = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = ServicoI18n.T("dialogo_selecionar_arquivos"),
            AllowMultiple = true,
            FileTypeFilter = tipos,
        });

        var caminhos = selecionados.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToList();
        if (caminhos.Count == 0)
            return;

        if (AdicionarArquivosExternos(caminhos) > 0)
            await VerificarDependenciasVideoAsync(caminhos);
    }

    private void AoArrastarSobre(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void AoSoltarArquivos(object? sender, DragEventArgs e)
    {
        var arquivos = e.Data.GetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToList() ?? [];
        if (arquivos.Count == 0)
            return;

        var adicionados = _gerenciadorFila.AdicionarArquivos(arquivos);
        if (adicionados.Count > 0)
        {
            SincronizarFila();
            await VerificarDependenciasVideoAsync(adicionados);
        }
        else
        {
            await DialogoMensagemWindow.ExibirAvisoAsync(this, ServicoI18n.T("aviso_titulo"), ServicoI18n.T("aviso_nenhum_arquivo_valido"));
        }
    }

    private async Task VerificarDependenciasVideoAsync(IReadOnlyList<string> arquivos, Action? aoConfirmar = null)
    {
        var possuiVideo = arquivos.Any(Tdl.Application.Strategies.FabricaProcessadores.EhVideo);
        if (!possuiVideo || _ctx.ManipuladorMidia.DependenciasDisponiveis())
        {
            aoConfirmar?.Invoke();
            return;
        }

        var modal = new ModalDependenciasWindow(_ctx, resolvido =>
        {
            if (resolvido)
            {
                _ = _controller.AoSelecionarArquivosAsync(_gerenciadorFila.Arquivos);
                aoConfirmar?.Invoke();
            }
        });
        await modal.ShowDialog(this);
    }

    private void RemoverArquivo(string caminho)
    {
        if (_gerenciadorFila.EmExecucao || _controller.IsRunning)
        {
            var atual = _controller.ArquivoAtual;
            if (!string.IsNullOrWhiteSpace(atual) && string.Equals(Path.GetFullPath(atual), Path.GetFullPath(caminho), StringComparison.OrdinalIgnoreCase))
                return;
            _controller.RemoverArquivoFila(caminho);
        }

        if (_gerenciadorFila.RemoverArquivo(caminho))
            SincronizarFila();
    }

    private void LimparFila()
    {
        if (_gerenciadorFila.EmExecucao || _controller.IsRunning)
            return;
        _gerenciadorFila.Limpar();
        SincronizarFila();
    }

    private void SincronizarFila()
    {
        _fila.RenderizarFila(_gerenciadorFila.Arquivos, _sidebar.IdiomaDestino);
        if (_gerenciadorFila.EmExecucao || _controller.IsRunning)
        {
            _fila.SetInterativo(false);
            return;
        }
        _footer.ConfigurarModoPronto(_gerenciadorFila.PossuiItens);
        _ = _controller.AoSelecionarArquivosAsync(_gerenciadorFila.Arquivos);
    }

    private void InspecionarIaArquivo(string caminhoArquivo)
    {
        var modal = new ModalConfirmacaoWhisperWindow(
            _ctx,
            Path.GetFileName(caminhoArquivo),
            autorizado =>
            {
                if (autorizado)
                {
                    var modelo = _ctx.PreferenciasRepo.Carregar().ModeloWhisper;
                    _gerenciadorFila.DefinirModeloWhisper(caminhoArquivo, modelo);
                    _fila.AtualizarStatusIa(_gerenciadorFila.ArquivosSemLegenda, _gerenciadorFila.ModelosIaPorArquivo, modelo);
                }
            },
            caminhoArquivo);
        _ = modal.ShowDialog(this);
    }

    private async void AoClicarIniciar()
    {
        if (!_gerenciadorFila.PossuiItens)
            return;

        await VerificarDependenciasVideoAsync(_gerenciadorFila.Arquivos, () =>
        {
            var prefs = _ctx.PreferenciasRepo.Carregar();
            var cfg = new ConfiguracaoPipeline(
                IdiomaDestino: _sidebar.IdiomaDestino,
                IdiomaOrigem: _sidebar.IdiomaOrigem,
                PoliticaSobrescrita: prefs.PoliticaSobrescrita,
                FormatoSaidaVideo: prefs.FormatoSaidaVideo,
                ManterLegendaExterna: _sidebar.ManterLegenda,
                HabilitarWhisper: prefs.TranscricaoHabilitada,
                ForcarWhisper: prefs.ForcarTranscricao,
                ModeloWhisperPadrao: prefs.ModeloWhisper,
                ProvedorTraducao: prefs.ProvedorTraducao,
                ModeloTraducao: prefs.ModeloTraducao,
                AceleracaoWhisper: prefs.AceleracaoWhisper);

            _controller.IniciarTraducao(
                _gerenciadorFila.Arquivos,
                _sidebar.IdiomaOrigem,
                _sidebar.IdiomaDestino,
                _sidebar.ManterLegenda,
                cfg,
                prefs.FormatoSaidaVideo);
        });
    }

    private void AoClicarCancelar()
    {
        _controller.CancelarTraducao();
        _footer.ConfigurarModoCancelando();
    }
}
