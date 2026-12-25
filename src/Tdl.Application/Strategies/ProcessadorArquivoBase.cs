using Tdl.Application.Translation;
using Tdl.Domain.Contracts;
using Tdl.Domain.Localization;
using Tdl.Domain.Ports;

namespace Tdl.Application.Strategies;

/// <summary>
/// Caminhos de saída planejados para um arquivo de entrada.
/// </summary>
public sealed record CaminhosSaida(string? Legenda, string? Video);

/// <summary>
/// Template Method para o ciclo de vida de processamento de qualquer arquivo (vídeo ou legenda avulsa).
/// </summary>
public abstract class ProcessadorArquivoBase
{
    protected Action<string> Log { get; }
    protected Action<int, int> UpdateProgress { get; }
    protected Func<string, bool> AskOverwrite { get; }
    protected Func<bool> IsRunning { get; }
    protected ITradutor Engine { get; }
    protected ICacheTraducaoPort Cache { get; }
    protected ILeitorLegendasPort LeitorLegendas { get; }
    protected Func<string, IEscudoTagsPort> CriarEscudo { get; }
    protected Func<string, bool>? AskWhisper { get; }
    protected Func<string, string, string>? AskOutputFormat { get; }
    protected Func<bool>? AskDependencies { get; }
    protected string? OutputDir { get; }
    protected ConfiguracaoPipeline? Config { get; }

    public CaminhosSaida? UltimosCaminhosSaida { get; protected set; }
    public string? UltimoIdiomaDetectado { get; protected set; }
    public bool TranscritoPorIa { get; protected set; }

    protected ProcessadorArquivoBase(
        Action<string> logCb,
        Action<int, int> progressCb,
        Func<string, bool> askOverwriteCb,
        Func<bool> isRunningCb,
        ITradutor engine,
        ICacheTraducaoPort cache,
        ILeitorLegendasPort leitorLegendas,
        Func<string, IEscudoTagsPort> criarEscudo,
        Func<string, bool>? askWhisperCb = null,
        Func<string, string, string>? askOutputFormatCb = null,
        Func<bool>? askDependenciesCb = null,
        string? outputDir = null,
        ConfiguracaoPipeline? config = null)
    {
        Log = logCb;
        UpdateProgress = progressCb;
        AskOverwrite = askOverwriteCb;
        IsRunning = isRunningCb;
        Engine = engine;
        Cache = cache;
        LeitorLegendas = leitorLegendas;
        CriarEscudo = criarEscudo;
        AskWhisper = askWhisperCb;
        AskOutputFormat = askOutputFormatCb;
        AskDependencies = askDependenciesCb;
        OutputDir = outputDir;
        Config = config;
    }

    public async Task<bool> ProcessAsync(
        string origem,
        string idiomaOrigem,
        string idiomaDestino,
        bool manterLegenda,
        CancellationToken ct = default)
    {
        var destNorm = Idiomas.NormalizarDestino(idiomaDestino);
        if (string.IsNullOrEmpty(destNorm))
        {
            Log($"[ERRO CRÍTICO] Idioma de destino inválido ou não suportado: '{idiomaDestino}'.");
            return false;
        }

        var (arqTrabalho, idiomaReal) = await PrepareAsync(origem, idiomaOrigem, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(arqTrabalho))
            return false;

        UltimoIdiomaDetectado = idiomaReal;

        var srcGoogle = Idiomas.ParaGoogle(idiomaReal);
        if (srcGoogle == "auto")
            Log("[AVISO] Idioma de origem indefinido no contêiner. Usando autodetecção.");
        else
            Log($"Idioma de origem: {idiomaReal} (Google: {srcGoogle})");

        var mesmoIdioma = string.Equals(srcGoogle, destNorm, StringComparison.OrdinalIgnoreCase);
        if (mesmoIdioma && !TratarMesmoIdioma(srcGoogle, arqTrabalho))
            return false;

        var caminhosSaida = GetOutputPaths(origem, destNorm, arqTrabalho);
        UltimosCaminhosSaida = caminhosSaida;

        if (!CheckConflicts(caminhosSaida, arqTrabalho))
            return false;

        var caminhoLegendaFinal = caminhosSaida.Legenda;
        var legendaPreexistente = !string.IsNullOrEmpty(caminhoLegendaFinal) && File.Exists(caminhoLegendaFinal);
        var legendaGeradaNestaExecucao = false;

        try
        {
            legendaGeradaNestaExecucao = await ExecutarEtapaTraducaoAsync(
                origem, arqTrabalho, caminhoLegendaFinal!, idiomaReal ?? "auto", destNorm, mesmoIdioma, ct)
                .ConfigureAwait(false);

            if (!legendaGeradaNestaExecucao || !IsRunning() || ct.IsCancellationRequested)
            {
                if (!legendaGeradaNestaExecucao)
                    Log("[ERRO CRÍTICO] Tradução falhou ou arquivo final ausente. Abortando multiplexação.");
                CleanupTemporary(arqTrabalho);
                LimparLegendaIntermediaria(caminhoLegendaFinal, origem, manterLegenda, legendaPreexistente, legendaGeradaNestaExecucao);
                return false;
            }

            FinalizeOutput(origem, caminhoLegendaFinal!, caminhosSaida, destNorm, arqTrabalho, manterLegenda);
            return true;
        }
        catch
        {
            CleanupTemporary(arqTrabalho);
            LimparLegendaIntermediaria(caminhoLegendaFinal, origem, manterLegenda, legendaPreexistente, legendaGeradaNestaExecucao);
            throw;
        }
    }

    public abstract CaminhosSaida GetOutputPaths(string origem, string idiomaDestino, string arqTrabalho);

    protected abstract Task<(string? ArquivoTrabalho, string? IdiomaReal)> PrepareAsync(
        string origem,
        string idiomaOrigem,
        CancellationToken ct);

    protected abstract bool ShouldSkipIfSameLanguage();

    protected abstract void CleanupTemporary(string arqTrabalho);

    protected abstract string GetTranslationMessage();

    protected abstract void FinalizeOutput(
        string origem,
        string legendaTraduzida,
        CaminhosSaida caminhosSaida,
        string idiomaDestino,
        string arqTrabalho,
        bool manterLegenda);

    protected virtual bool DeveCopiarSemTraduzir() => TranscritoPorIa;

    protected static void GarantirDiretorioExiste(string? diretorio)
    {
        if (!string.IsNullOrWhiteSpace(diretorio))
            Directory.CreateDirectory(diretorio);
    }

    private async Task<bool> ExecutarEtapaTraducaoAsync(
        string origem,
        string arqTrabalho,
        string caminhoLegendaFinal,
        string idiomaReal,
        string idiomaDestino,
        bool mesmoIdioma,
        CancellationToken ct)
    {
        if (mesmoIdioma && DeveCopiarSemTraduzir())
        {
            File.Copy(arqTrabalho, caminhoLegendaFinal, overwrite: true);
            return true;
        }

        Log(GetTranslationMessage());
        var escudo = CriarEscudo(Path.GetFileName(origem));
        var servico = new ServicoTraducao(
            engine: Engine,
            escudo: escudo,
            cache: Cache,
            leitorLegendas: LeitorLegendas,
            logger: Log,
            progressCallback: UpdateProgress,
            isCancelledCallback: () => !IsRunning() || ct.IsCancellationRequested);

        var ok = await servico.PipelineAsync(arqTrabalho, caminhoLegendaFinal, idiomaReal, idiomaDestino, ct: ct)
            .ConfigureAwait(false);
        return ok && File.Exists(caminhoLegendaFinal);
    }

    private bool TratarMesmoIdioma(string srcGoogle, string arqTrabalho)
    {
        if (ShouldSkipIfSameLanguage())
        {
            Log($"-> Origem e destino iguais ({srcGoogle}). Arquivo pulado.");
            CleanupTemporary(arqTrabalho);
            return false;
        }

        if (DeveCopiarSemTraduzir())
            Log($"[INFO] Origem e destino iguais ({srcGoogle}). Embutindo legenda transcrita diretamente.");
        else
            Log($"[INFO] Origem declarada igual ao destino ({srcGoogle}). Prosseguindo com tradução da legenda avulsa.");

        return true;
    }

    public static void LimparLegendaIntermediaria(
        string? caminhoLegendaFinal,
        string origem,
        bool manterLegenda,
        bool legendaPreexistente,
        bool legendaGeradaNestaExecucao)
    {
        if (manterLegenda || string.IsNullOrEmpty(caminhoLegendaFinal) || !File.Exists(caminhoLegendaFinal))
            return;

        if (string.Equals(Path.GetFullPath(caminhoLegendaFinal), Path.GetFullPath(origem), StringComparison.OrdinalIgnoreCase))
            return;

        if (!legendaGeradaNestaExecucao && legendaPreexistente)
            return;

        try
        {
            File.Delete(caminhoLegendaFinal);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private bool CheckConflicts(CaminhosSaida caminhosSaida, string arqTrabalho)
    {
        var conflitos = new List<string>();
        if (!string.IsNullOrEmpty(caminhosSaida.Legenda) && File.Exists(caminhosSaida.Legenda))
            conflitos.Add(Path.GetFileName(caminhosSaida.Legenda));
        if (!string.IsNullOrEmpty(caminhosSaida.Video) && File.Exists(caminhosSaida.Video))
            conflitos.Add(Path.GetFileName(caminhosSaida.Video));

        if (conflitos.Count == 0)
            return true;

        var nomes = string.Join(", ", conflitos);
        if (Config is not null)
        {
            if (Config.PoliticaSobrescrita == "sobrescrever")
            {
                Log($"-> Sobrescrita automática conforme política configurada ({nomes}).");
                return true;
            }
            if (Config.PoliticaSobrescrita == "pular")
            {
                Log($"-> Arquivo pulado conforme política de sobrescrita ({nomes}).");
                CleanupTemporary(arqTrabalho);
                return false;
            }
        }

        Log($"Aguardando confirmação para sobrescrever: {nomes}...");
        if (!AskOverwrite(nomes))
        {
            Log("-> Arquivo pulado pelo usuário (não sobrescrever).");
            CleanupTemporary(arqTrabalho);
            return false;
        }

        Log("-> Sobrescrita confirmada. Continuando...");
        return true;
    }
}
