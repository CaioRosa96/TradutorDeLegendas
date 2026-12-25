using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Tdl.Adapters.Media.Containers;
using Tdl.Adapters.Media.Hardware;
using Tdl.Adapters.Media.Locator;
using Tdl.Adapters.Media.Subtitles;
using Tdl.Adapters.Media.Whisper;
using Tdl.Adapters.Persistence.Glossary;
using Tdl.Adapters.Persistence.Preferences;
using Tdl.Adapters.Persistence.Sqlite;
using Tdl.Adapters.Translation;
using Tdl.Adapters.Translation.AniList;
using Tdl.Application.Diagnostics;
using Tdl.Application.Strategies;
using Tdl.Application.Transcription;
using Tdl.Domain.Config;
using Tdl.Domain.Contracts;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Localization;
using Tdl.Domain.Ports;
using Tdl.Presentation.Logging;

namespace Tdl.Cli;

/// <summary>
/// Executa os fluxos --check, --headless e --feed-glossary com paridade total ao tradutor/cli.py.
/// </summary>
public sealed class CliRunner
{
    private readonly TextWriter _stdout;
    private readonly TextWriter _stderr;
    private readonly TextReader _stdin;
    private readonly LoggerRotativo _logger;
    private readonly string _diretorioExecucao;
    private readonly IManipuladorMidiaPort? _midiaOverride;
    private readonly IDetectorHardwareGpuPort? _gpuOverride;
    private readonly Func<string, string, ITradutor>? _tradutorFactoryOverride;
    private readonly ICacheTraducaoPort? _cacheOverride;
    private readonly ILeitorLegendasPort? _leitorOverride;

    public CliRunner(
        TextWriter? stdout = null,
        TextWriter? stderr = null,
        TextReader? stdin = null,
        LoggerRotativo? logger = null,
        string? diretorioExecucao = null,
        IManipuladorMidiaPort? midiaOverride = null,
        IDetectorHardwareGpuPort? gpuOverride = null,
        Func<string, string, ITradutor>? tradutorFactoryOverride = null,
        ICacheTraducaoPort? cacheOverride = null,
        ILeitorLegendasPort? leitorOverride = null)
    {
        _stdout = stdout ?? Console.Out;
        _stderr = stderr ?? Console.Error;
        _stdin = stdin ?? Console.In;
        _logger = logger ?? new LoggerRotativo();
        _diretorioExecucao = diretorioExecucao ?? AppContext.BaseDirectory;
        _midiaOverride = midiaOverride;
        _gpuOverride = gpuOverride;
        _tradutorFactoryOverride = tradutorFactoryOverride;
        _cacheOverride = cacheOverride;
        _leitorOverride = leitorOverride;
    }

    public async Task<int> ExecutarAsync(IReadOnlyList<string> args, CancellationToken ct = default)
    {
        var (opts, erroParse) = CliArgParser.Parse(args);
        if (erroParse is not null || opts is null)
        {
            var falhaParse = new ResultadoExecucaoCli(
                "ERRO_FATAL_ARQUIVO", (int)CodigoSaidaCli.ErroFatalArquivo,
                string.Empty, null, null, null, "pt", null, 0, false, 0.0, erroParse);
            return EmitirResposta(falhaParse, args.Contains("--json") || args.Contains("--json-output"), CriarLog(args.Contains("--json") || args.Contains("--json-output")));
        }

        if (opts.ShowHelp)
        {
            await _stdout.WriteLineAsync(CliArgParser.TextoAjuda).ConfigureAwait(false);
            return 0;
        }

        var log = CriarLog(opts.JsonOutput);

        if (opts.FeedGlossary)
            return await ExecutarAlimentarGlossarioInterativoAsync(ct).ConfigureAwait(false);

        var prefsRepo = new PreferenciasUsuarioRepository(diretorioBase: _diretorioExecucao);
        var prefs = prefsRepo.Carregar();
        var localizador = new LocalizadorFerramentasMidia(
            _diretorioExecucao,
            () => prefs.MkvtoolnixCustom,
            () => prefs.FfmpegCustom);
        var midia = _midiaOverride ?? new AdaptadorMkvToolNixFfmpeg(localizador);
        var detectorGpu = _gpuOverride ?? new DetectorHardwareGpu();

        if (opts.Check)
            return ExecutarModoCheck(midia, detectorGpu, opts.JsonOutput, log);

        var sw = Stopwatch.StartNew();
        if (string.IsNullOrWhiteSpace(opts.Input))
        {
            var faltando = CriarResultado(
                "ERRO_FATAL_ARQUIVO", CodigoSaidaCli.ErroFatalArquivo,
                string.Empty, string.IsNullOrWhiteSpace(opts.Dest) ? "pt" : opts.Dest,
                opts.AnimeTitle, sw,
                errorMessage: "O argumento -i/--input e obrigatorio quando --check nao for informado.");
            return EmitirResposta(faltando, opts.JsonOutput, log);
        }

        if (opts.ForceWhisper)
            opts.EnableWhisper = true;

        var inputPath = Path.GetFullPath(opts.Input);
        var destNorm = Idiomas.NormalizarDestino(opts.Dest);
        if (string.IsNullOrEmpty(destNorm))
        {
            var suportados = string.Join(", ", Idiomas.DestinosSuportados);
            var invalido = CriarResultado(
                "ERRO_FATAL_ARQUIVO", CodigoSaidaCli.ErroFatalArquivo,
                inputPath, opts.Dest, opts.AnimeTitle, sw,
                errorMessage: $"Idioma de destino invalido: '{opts.Dest}'. Destinos suportados: {suportados}");
            return EmitirResposta(invalido, opts.JsonOutput, log);
        }

        var srcNorm = Idiomas.ParaGoogle(opts.Src);
        if (!File.Exists(inputPath))
        {
            var inexistente = CriarResultado(
                "ERRO_FATAL_ARQUIVO", CodigoSaidaCli.ErroFatalArquivo,
                inputPath, destNorm, opts.AnimeTitle, sw,
                sourceLangDetected: srcNorm,
                errorMessage: $"Arquivo de entrada inexistente: {inputPath}");
            return EmitirResposta(inexistente, opts.JsonOutput, log);
        }

        var isVideo = FabricaProcessadores.EhVideo(inputPath);
        if (isVideo)
        {
            var precond = ValidarPrecondicoesVideo(midia, inputPath, srcNorm, destNorm, opts, sw);
            if (precond is not null)
                return EmitirResposta(precond, opts.JsonOutput, log);
        }

        var glossCount = await EnriquecerGlossarioAsync(inputPath, opts, log, ct).ConfigureAwait(false);
        var resultado = await ExecutarPipelineAsync(
            inputPath, isVideo, srcNorm, destNorm, opts, glossCount, sw, midia, detectorGpu,
            prefs.BackendGpuWhisper, prefs.ModeloWhisper, prefs.AutoAlimentarAnilist, log, ct)
            .ConfigureAwait(false);

        return EmitirResposta(resultado, opts.JsonOutput, log);
    }

    private int ExecutarModoCheck(
        IManipuladorMidiaPort midia,
        IDetectorHardwareGpuPort detectorGpu,
        bool jsonOutput,
        Action<string> log)
    {
        var dirLogs = LoggerRotativo.EscolherDiretorioLogs(diretorioExecucao: _diretorioExecucao);
        var diag = ServicoDiagnosticoSistema.Executar(
            midia,
            detectorGpu,
            () =>
            {
                if (_cacheOverride is not null)
                    return (_cacheOverride, "in-memory");
                var repo = new RepositorioCacheSqlite(diretorioExecucao: _diretorioExecucao);
                return (repo, repo.DbPath);
            },
            _diretorioExecucao,
            dirLogs);

        if (jsonOutput)
        {
            var json = JsonSerializer.Serialize(diag, TdlCliJsonContext.Relaxed.ResultadoDiagnosticoCli);
            _stdout.WriteLine(json);
            _stdout.Flush();
            return diag.ExitCode;
        }

        log(ServicoDiagnosticoSistema.FormatarRelatorio(diag));
        return diag.ExitCode;
    }

    private ResultadoExecucaoCli? ValidarPrecondicoesVideo(
        IManipuladorMidiaPort midia,
        string inputPath,
        string srcNorm,
        string destNorm,
        CliOptions opts,
        Stopwatch sw)
    {
        if (!midia.DependenciasDisponiveis())
        {
            return CriarResultado(
                "DEPENDENCIA_AUSENTE", CodigoSaidaCli.DependenciaAusente,
                inputPath, destNorm, opts.AnimeTitle, sw,
                sourceLangDetected: srcNorm,
                errorMessage: "MKVToolNix nao encontrado ou dependencias ausentes.");
        }

        if (opts.SkipIfTargetExists)
        {
            try
            {
                foreach (var lang in midia.ListarIdiomasLegendas([inputPath]))
                {
                    if (string.Equals(Idiomas.ParaGoogle(lang), destNorm, StringComparison.OrdinalIgnoreCase))
                    {
                        return CriarResultado(
                            "IGNORADO_IDIOMA_EXISTENTE", CodigoSaidaCli.IgnoradoIdiomaExistente,
                            inputPath, destNorm, opts.AnimeTitle, sw,
                            outputVideoPath: inputPath,
                            sourceLangDetected: lang);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Warning($"Falha ao checar trilhas existentes: {ex.Message}");
            }
        }

        try
        {
            var semLegenda = midia.IdentificarVideosSemLegenda([inputPath]);
            if (semLegenda.Contains(inputPath) && !opts.EnableWhisper)
            {
                return CriarResultado(
                    "SEM_LEGENDA_DISPONIVEL", CodigoSaidaCli.SemLegendaDisponivel,
                    inputPath, destNorm, opts.AnimeTitle, sw,
                    sourceLangDetected: srcNorm,
                    errorMessage: "O video nao possui legendas embutidas e Whisper esta desativado.");
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"Falha ao inspecionar presenca de legendas: {ex.Message}");
        }

        return null;
    }

    private async Task<int> EnriquecerGlossarioAsync(string inputPath, CliOptions opts, Action<string> log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(opts.AnimeTitle) && opts.AnilistId is null)
            return 0;

        try
        {
            var servico = new ServicoAniListGraphQl();
            var pastaGloss = Path.Combine(_diretorioExecucao, "glossarios");
            var caminho = await servico.AutoAlimentarAsync(inputPath, pastaGloss, opts.AnimeTitle, opts.AnilistId, ct)
                .ConfigureAwait(false);
            if (!string.IsNullOrEmpty(caminho) && File.Exists(caminho))
                return File.ReadLines(caminho, Encoding.UTF8).Count(static l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#'));
        }
        catch (Exception ex)
        {
            log($"[AVISO] Falha ao auto-alimentar glossario: {ex.Message}");
        }

        return 0;
    }

    private async Task<ResultadoExecucaoCli> ExecutarPipelineAsync(
        string inputPath,
        bool isVideo,
        string srcNorm,
        string destNorm,
        CliOptions opts,
        int glossaryCount,
        Stopwatch sw,
        IManipuladorMidiaPort midia,
        IDetectorHardwareGpuPort detectorGpu,
        string backendGpu,
        string modeloWhisper,
        bool autoAlimentarAnilist,
        Action<string> log,
        CancellationToken ct)
    {
        var configCli = new ConfiguracaoPipeline(
            IdiomaDestino: destNorm,
            IdiomaOrigem: srcNorm,
            PoliticaSobrescrita: opts.Overwrite ? "sobrescrever" : "pular",
            FormatoSaidaVideo: "converter_mkv",
            ManterLegendaExterna: opts.KeepExternalSub,
            HabilitarWhisper: opts.EnableWhisper,
            ForcarWhisper: opts.ForceWhisper,
            ModeloWhisperPadrao: modeloWhisper,
            ProvedorTraducao: opts.Provider,
            ModeloTraducao: opts.Model,
            AceleracaoWhisper: opts.WhisperDevice,
            BaixarRuntimeGpu: opts.DownloadGpuRuntime);

        try
        {
            var engine = _tradutorFactoryOverride is not null
                ? _tradutorFactoryOverride(opts.Provider, opts.Model)
                : FabricaTradutores.Criar(opts.Provider, opts.Model, ConstantesPipeline.MaxRetentativas, logger: log);

            var cache = _cacheOverride ?? new RepositorioCacheSqlite(diretorioExecucao: _diretorioExecucao);
            var leitor = _leitorOverride ?? new LeitorLegendasArquivo();
            var carregadorGloss = new CarregadorGlossarioDisco(diretorioBase: _diretorioExecucao);
            IBuscadorEntidadesPort? buscadorAnilist =
                (autoAlimentarAnilist && string.IsNullOrWhiteSpace(opts.AnimeTitle) && opts.AnilistId is null)
                    ? new AdaptadorAniListGraphQl(carregadorGloss.DiretorioGlossarios, persistirArquivo: true)
                    : null;
            var repoModelos = new RepositorioModelosWhisper(_diretorioExecucao);
            var repoRuntime = new RepositorioRuntimeGpu(_diretorioExecucao);
            var fabricaWhisper = new FabricaTranscritores(
                detectorGpu,
                repoRuntime,
                repoModelos,
                (gpu, cpu, cb) => new TranscritorResiliente(gpu, cpu, cb),
                _diretorioExecucao);

            var processador = FabricaProcessadores.Criar(
                filepath: inputPath,
                logCb: log,
                progressCb: (_, _) => { },
                askOverwriteCb: _ => opts.Overwrite,
                isRunningCb: () => !ct.IsCancellationRequested,
                engine: engine,
                cache: cache,
                leitorLegendas: leitor,
                criarEscudo: nomeVideo => carregadorGloss.Carregar(
                    nomeVideo,
                    autoAlimentarAnilist && buscadorAnilist is not null,
                    buscadorAnilist),
                manipuladorMidia: midia,
                criarTranscritor: (mod, acc, baixarRt, cb) => fabricaWhisper.Criar(mod, acc, backendGpu, baixarRt, cb),
                askWhisperCb: _ => opts.EnableWhisper,
                askOutputFormatCb: (_, _) => "converter_mkv",
                outputDir: opts.OutputDir,
                config: configCli);

            var sucesso = await processador.ProcessAsync(inputPath, srcNorm, destNorm, opts.KeepExternalSub, ct)
                .ConfigureAwait(false);
            var detectedSrc = !string.IsNullOrEmpty(processador.UltimoIdiomaDetectado)
                ? processador.UltimoIdiomaDetectado
                : srcNorm;

            if (sucesso)
            {
                var caminhos = processador.UltimosCaminhosSaida ?? processador.GetOutputPaths(inputPath, destNorm, inputPath);
                var outSub = (opts.KeepExternalSub || !isVideo) ? caminhos.Legenda : null;
                return CriarResultado(
                    "SUCESSO", CodigoSaidaCli.Sucesso,
                    inputPath, destNorm, opts.AnimeTitle, sw,
                    outputVideoPath: caminhos.Video,
                    outputSubtitlePath: outSub,
                    sourceLangDetected: detectedSrc,
                    glossaryTermsCount: glossaryCount,
                    usedWhisperTranscription: processador.TranscritoPorIa);
            }

            return CriarResultado(
                "ERRO_FATAL_ARQUIVO", CodigoSaidaCli.ErroFatalArquivo,
                inputPath, destNorm, opts.AnimeTitle, sw,
                sourceLangDetected: detectedSrc,
                glossaryTermsCount: glossaryCount,
                errorMessage: "Processamento nao concluido.");
        }
        catch (ExcecaoAutenticacaoProvedor ex)
        {
            return CriarResultado(
                "ERRO_AUTENTICACAO", CodigoSaidaCli.ErroAutenticacao,
                inputPath, destNorm, opts.AnimeTitle, sw,
                sourceLangDetected: srcNorm,
                glossaryTermsCount: glossaryCount,
                errorMessage: $"Falha de autenticacao no provedor: {ex.Message}");
        }
        catch (ExcecaoDisjuntorAberto ex)
        {
            return CriarResultado(
                "ERRO_REDE_OU_DISJUNTOR", CodigoSaidaCli.ErroRedeOuDisjuntor,
                inputPath, destNorm, opts.AnimeTitle, sw,
                sourceLangDetected: srcNorm,
                glossaryTermsCount: glossaryCount,
                errorMessage: $"Circuit Breaker aberto: {ex.Message}");
        }
        catch (Exception ex)
        {
            var msgLower = ex.Message.ToLowerInvariant();
            var ehRede = msgLower.Contains("circuit breaker", StringComparison.Ordinal)
                || msgLower.Contains("disjuntor", StringComparison.Ordinal)
                || msgLower.Contains("rate limit", StringComparison.Ordinal)
                || msgLower.Contains("conexao", StringComparison.Ordinal);

            return CriarResultado(
                ehRede ? "ERRO_REDE_OU_DISJUNTOR" : "ERRO_FATAL_ARQUIVO",
                ehRede ? CodigoSaidaCli.ErroRedeOuDisjuntor : CodigoSaidaCli.ErroFatalArquivo,
                inputPath, destNorm, opts.AnimeTitle, sw,
                sourceLangDetected: srcNorm,
                glossaryTermsCount: glossaryCount,
                errorMessage: ex.Message);
        }
    }

    private async Task<int> ExecutarAlimentarGlossarioInterativoAsync(CancellationToken ct)
    {
        await _stdout.WriteLineAsync(new string('=', 50)).ConfigureAwait(false);
        await _stdout.WriteLineAsync("EXTRATOR AUTOMATICO DE PERSONAGENS (AniList)").ConfigureAwait(false);
        await _stdout.WriteLineAsync(new string('=', 50)).ConfigureAwait(false);
        await _stdout.WriteAsync("Digite o nome do anime que deseja buscar: ").ConfigureAwait(false);
        var busca = (await _stdin.ReadLineAsync(ct).ConfigureAwait(false))?.Trim();
        if (string.IsNullOrEmpty(busca))
            return 0;

        var servico = new ServicoAniListGraphQl();
        var animes = await servico.BuscarAnimeAsync(busca, ct).ConfigureAwait(false);
        if (animes.Count == 0)
        {
            await _stdout.WriteLineAsync("Nenhum anime encontrado.").ConfigureAwait(false);
            return 1;
        }

        for (var i = 0; i < animes.Count; i++)
            await _stdout.WriteLineAsync($"[{i + 1}] {animes[i].Title?.Romaji} / {animes[i].Title?.English}").ConfigureAwait(false);

        await _stdout.WriteAsync("Escolha o numero do anime (Enter para cancelar): ").ConfigureAwait(false);
        var escolha = (await _stdin.ReadLineAsync(ct).ConfigureAwait(false))?.Trim();
        if (!int.TryParse(escolha, out var idx) || idx < 1 || idx > animes.Count)
            return 0;

        var escolhido = animes[idx - 1];
        var titulo = escolhido.Title?.Romaji ?? escolhido.Title?.English ?? busca;
        var personagens = await servico.BuscarPersonagensAsync(escolhido.Id, ct).ConfigureAwait(false);
        var nomes = ServicoAniListGraphQl.ExtrairNomesOrdenados(personagens);
        var pastaGloss = Path.Combine(_diretorioExecucao, "glossarios");
        var caminho = ServicoAniListGraphQl.SalvarGlossarioArquivo(pastaGloss, titulo, escolhido.Id, titulo, nomes);
        await _stdout.WriteLineAsync($"[SUCESSO] {nomes.Count} termos salvos em: {caminho}").ConfigureAwait(false);
        return 0;
    }

    private Action<string> CriarLog(bool jsonOutput) => msg =>
    {
        _logger.Info(msg);
        if (jsonOutput)
        {
            _stderr.WriteLine(msg);
            _stderr.Flush();
        }
        else
        {
            _stdout.WriteLine(msg);
        }
    };

    private int EmitirResposta(ResultadoExecucaoCli resultado, bool jsonOutput, Action<string> log)
    {
        if (jsonOutput)
        {
            var json = JsonSerializer.Serialize(resultado, TdlCliJsonContext.Relaxed.ResultadoExecucaoCli);
            _stdout.WriteLine(json);
            _stdout.Flush();
            return resultado.ExitCode;
        }

        log($"Status: {resultado.Status} (Exit Code: {resultado.ExitCode})");
        if (!string.IsNullOrEmpty(resultado.ErrorMessage))
            log($"Erro: {resultado.ErrorMessage}");
        if (!string.IsNullOrEmpty(resultado.OutputVideoPath))
            log($"Video final: {resultado.OutputVideoPath}");
        if (!string.IsNullOrEmpty(resultado.OutputSubtitlePath))
            log($"Legenda final: {resultado.OutputSubtitlePath}");
        return resultado.ExitCode;
    }

    private static ResultadoExecucaoCli CriarResultado(
        string status,
        CodigoSaidaCli exitCode,
        string inputPath,
        string targetLang,
        string? animeTitle,
        Stopwatch sw,
        string? outputVideoPath = null,
        string? outputSubtitlePath = null,
        string? sourceLangDetected = null,
        int glossaryTermsCount = 0,
        bool usedWhisperTranscription = false,
        string? errorMessage = null) =>
        new(
            Status: status,
            ExitCode: (int)exitCode,
            InputPath: inputPath,
            OutputVideoPath: outputVideoPath,
            OutputSubtitlePath: outputSubtitlePath,
            SourceLangDetected: sourceLangDetected,
            TargetLang: targetLang,
            AnimeTitleUsed: animeTitle,
            GlossaryTermsCount: glossaryTermsCount,
            UsedWhisperTranscription: usedWhisperTranscription,
            ElapsedSeconds: Math.Round(sw.Elapsed.TotalSeconds, 2),
            ErrorMessage: errorMessage);
}
