using System.Diagnostics;
using Tdl.Application.Strategies;
using Tdl.Domain.Contracts;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Localization;
using Tdl.Domain.Ports;

namespace Tdl.Application.Orchestration;

/// <summary>
/// Orquestra o pipeline de tradução em lote compartilhando motor/disjuntor e cache durante toda a fila.
/// </summary>
public sealed class OrquestradorTraducoes
{
    private readonly Func<string, string, ITradutor> _criarTradutor;
    private readonly ICacheTraducaoPort _cache;
    private readonly ILeitorLegendasPort _leitorLegendas;
    private readonly Func<string, IEscudoTagsPort> _criarEscudo;
    private readonly IManipuladorMidiaPort _midia;
    private readonly Func<string, string, bool, Action<string>, ITranscritor>? _criarTranscritor;
    private readonly Action<string>? _gravarLogArquivo;

    private readonly object _lockExecucao = new();
    private List<string> _filaTrabalho = [];
    private CancellationTokenSource? _cts;
    private bool _isRunning;
    private IInteracaoUsuarioPort? _porta;

    public bool IsRunning
    {
        get { lock (_lockExecucao) return _isRunning; }
    }

    public string? ArquivoEmProcessamento { get; private set; }

    public OrquestradorTraducoes(
        Func<string, string, ITradutor> criarTradutor,
        ICacheTraducaoPort cache,
        ILeitorLegendasPort leitorLegendas,
        Func<string, IEscudoTagsPort> criarEscudo,
        IManipuladorMidiaPort midia,
        Func<string, string, bool, Action<string>, ITranscritor>? criarTranscritor = null,
        Action<string>? gravarLogArquivo = null)
    {
        _criarTradutor = criarTradutor;
        _cache = cache;
        _leitorLegendas = leitorLegendas;
        _criarEscudo = criarEscudo;
        _midia = midia;
        _criarTranscritor = criarTranscritor;
        _gravarLogArquivo = gravarLogArquivo;
    }

    public void DefinirPortaInteracao(IInteracaoUsuarioPort porta) => _porta = porta;

    public bool Iniciar(
        IReadOnlyList<string> arquivos,
        string? idiomaOrigem = null,
        string? idiomaDestino = null,
        bool? manterLegenda = null,
        ConfiguracaoPipeline? config = null,
        string politicaFormatoPreferencia = "perguntar")
    {
        if (config is not null)
        {
            idiomaOrigem ??= config.IdiomaOrigem;
            idiomaDestino ??= config.IdiomaDestino;
            manterLegenda ??= config.ManterLegendaExterna;
        }

        var copiaFila = arquivos.ToList();
        CancellationTokenSource cts;
        lock (_lockExecucao)
        {
            if (_isRunning)
                return false;
            _isRunning = true;
            _filaTrabalho = [.. copiaFila];
            cts = new CancellationTokenSource();
            _cts = cts;
        }

        _ = Task.Run(() => ProcessarArquivosAsync(
            copiaFila,
            idiomaOrigem ?? "auto",
            idiomaDestino ?? "pt",
            manterLegenda ?? false,
            config,
            politicaFormatoPreferencia,
            cts));

        return true;
    }

    public void Parar()
    {
        CancellationTokenSource? cts;
        lock (_lockExecucao)
        {
            _isRunning = false;
            cts = _cts;
        }
        cts?.Cancel();
    }

    public bool RemoverArquivoFila(string caminho)
    {
        var norm = Path.GetFullPath(caminho);
        lock (_lockExecucao)
        {
            for (var i = 0; i < _filaTrabalho.Count; i++)
            {
                if (string.Equals(Path.GetFullPath(_filaTrabalho[i]), norm, StringComparison.OrdinalIgnoreCase))
                {
                    _filaTrabalho.RemoveAt(i);
                    return true;
                }
            }
        }
        return false;
    }

    public async Task ProcessarArquivosAsync(
        IReadOnlyList<string> arquivos,
        string idiomaOrigem,
        string idiomaDestino,
        bool manterLegenda,
        ConfiguracaoPipeline? config,
        string politicaFormatoPreferencia = "perguntar",
        CancellationTokenSource? ctsExterno = null)
    {
        var ct = ctsExterno?.Token ?? CancellationToken.None;
        Action<string> log = msg =>
        {
            _gravarLogArquivo?.Invoke(msg);
            _porta?.Log(msg);
        };

        try
        {
            var destNorm = Idiomas.NormalizarDestino(idiomaDestino);
            if (string.IsNullOrEmpty(destNorm))
            {
                log($"[ERRO CRÍTICO] Idioma de destino inválido ou não suportado: '{idiomaDestino}'. Operação cancelada.");
                return;
            }

            var swTotal = Stopwatch.StartNew();
            lock (_lockExecucao)
            {
                _isRunning = true;
                _filaTrabalho = arquivos.ToList();
            }

            var totalArquivos = arquivos.Count;
            var arquivosSucesso = 0;

            log(new string('=', 60));
            log($"INICIANDO PROCESSAMENTO EM LOTE: {totalArquivos} arquivo(s)");
            log(new string('=', 60));

            var provedor = config?.ProvedorTraducao ?? "google";
            var modelo = config?.ModeloTraducao ?? string.Empty;
            var engineCompartilhado = _criarTradutor(provedor, modelo);

            for (var i = 0; i < totalArquivos; i++)
            {
                if (!IsRunning || ct.IsCancellationRequested)
                    break;

                var origem = arquivos[i];
                bool aindaNaFila;
                lock (_lockExecucao)
                    aindaNaFila = _filaTrabalho.Contains(origem, StringComparer.OrdinalIgnoreCase);

                if (!aindaNaFila)
                {
                    log($"\n--- Arquivo [{i + 1}/{totalArquivos}]: {Path.GetFileName(origem)} (removido da fila, pulando) ---");
                    continue;
                }

                ArquivoEmProcessamento = origem;
                try
                {
                    var swArquivo = Stopwatch.StartNew();
                    log($"\n--- Arquivo [{i + 1}/{totalArquivos}]: {Path.GetFileName(origem)} ---");

                    var processador = FabricaProcessadores.Criar(
                        filepath: origem,
                        logCb: log,
                        progressCb: (c, t) => _porta?.Progresso(c, t),
                        askOverwriteCb: nomes => _porta?.ConfirmarSobrescrita(nomes) ?? false,
                        isRunningCb: () => IsRunning && !ct.IsCancellationRequested,
                        engine: engineCompartilhado,
                        cache: _cache,
                        leitorLegendas: _leitorLegendas,
                        criarEscudo: _criarEscudo,
                        manipuladorMidia: _midia,
                        criarTranscritor: _criarTranscritor,
                        askWhisperCb: _porta is null ? null : nome => _porta.AutorizarWhisper(nome),
                        askOutputFormatCb: _porta is null ? null : (nome, ext) => _porta.EscolherFormatoSaida(nome, ext),
                        askDependenciesCb: _porta is null ? null : () => _porta.SolicitarDependencias(),
                        config: config,
                        politicaFormatoPreferencia: politicaFormatoPreferencia);

                    var ok = await processador.ProcessAsync(origem, idiomaOrigem, destNorm, manterLegenda, ct)
                        .ConfigureAwait(false);

                    if (ok)
                    {
                        log($"-> Sucesso! Tempo gasto: {(int)swArquivo.Elapsed.TotalSeconds}s.");
                        arquivosSucesso++;
                    }
                }
                catch (ExcecaoAutenticacaoProvedor ex)
                {
                    log($"[ERRO CRÍTICO] Falha de autenticação/credencial em {Path.GetFileName(origem)}: {ex.Message}. Interrompendo fila.");
                    break;
                }
                catch (ExcecaoDisjuntorAberto ex)
                {
                    log($"[ERRO CRÍTICO] Disjuntor aberto durante {Path.GetFileName(origem)}: {ex.Message}. Interrompendo fila para evitar bloqueio.");
                    break;
                }
                catch (Exception ex)
                {
                    if (ex.Message.Contains("circuit breaker", StringComparison.OrdinalIgnoreCase)
                        || ex.Message.Contains("disjuntor", StringComparison.OrdinalIgnoreCase))
                    {
                        log($"[ERRO CRÍTICO] Disjuntor aberto durante {Path.GetFileName(origem)}: {ex.Message}. Interrompendo fila para evitar bloqueio.");
                        break;
                    }
                    log($"[ERRO CRÍTICO] Falha no arquivo {Path.GetFileName(origem)}: {ex.Message}");
                }
            }

            log("\n" + new string('=', 60));
            log("PROCESSAMENTO EM LOTE FINALIZADO");
            log($"Sucesso: {arquivosSucesso} de {totalArquivos} arquivos.");
            log($"Tempo Total Gasto: {(int)swTotal.Elapsed.TotalSeconds}s");
            log(new string('=', 60));
        }
        finally
        {
            lock (_lockExecucao)
            {
                ArquivoEmProcessamento = null;
                _isRunning = false;
                _filaTrabalho.Clear();
                if (ReferenceEquals(_cts, ctsExterno))
                    _cts = null;
            }
            ctsExterno?.Dispose();
            _porta?.AoConcluir();
        }
    }
}
