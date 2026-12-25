using Tdl.Domain.Contracts;
using Tdl.Domain.Localization;
using Tdl.Domain.Ports;

namespace Tdl.Application.Strategies;

/// <summary>
/// Estratégia de processamento direto para legendas avulsas (.srt, .ass, .txt).
/// </summary>
public sealed class ProcessadorLegendaAvulsa : ProcessadorArquivoBase
{
    public ProcessadorLegendaAvulsa(
        Action<string> logCb,
        Action<int, int> progressCb,
        Func<string, bool> askOverwriteCb,
        Func<bool> isRunningCb,
        ITradutor engine,
        ICacheTraducaoPort cache,
        ILeitorLegendasPort leitorLegendas,
        Func<string, IEscudoTagsPort> criarEscudo,
        string? outputDir = null,
        ConfiguracaoPipeline? config = null)
        : base(logCb, progressCb, askOverwriteCb, isRunningCb, engine, cache, leitorLegendas, criarEscudo,
            outputDir: outputDir, config: config)
    {
    }

    protected override Task<(string? ArquivoTrabalho, string? IdiomaReal)> PrepareAsync(
        string origem,
        string idiomaOrigem,
        CancellationToken ct) =>
        Task.FromResult<(string?, string?)>((origem, idiomaOrigem));

    protected override bool ShouldSkipIfSameLanguage() => false;

    protected override void CleanupTemporary(string arqTrabalho)
    {
    }

    public override CaminhosSaida GetOutputPaths(string origem, string idiomaDestino, string arqTrabalho)
    {
        var destinoDir = !string.IsNullOrWhiteSpace(OutputDir) ? OutputDir : (Path.GetDirectoryName(origem) ?? string.Empty);
        GarantirDiretorioExiste(destinoDir);

        var nomeSemExt = Path.GetFileNameWithoutExtension(origem);
        var ext = Path.GetExtension(origem);
        var sufixo = (Idiomas.NormalizarDestino(idiomaDestino) ?? Idiomas.ParaGoogle(idiomaDestino)).ToUpperInvariant();
        return new CaminhosSaida(Path.Combine(destinoDir, $"{nomeSemExt}_{sufixo}{ext}"), null);
    }

    protected override string GetTranslationMessage() => "[Etapa 1/1] Tradução via Motor Injetado";

    protected override void FinalizeOutput(
        string origem,
        string legendaTraduzida,
        CaminhosSaida caminhosSaida,
        string idiomaDestino,
        string arqTrabalho,
        bool manterLegenda)
    {
    }
}
