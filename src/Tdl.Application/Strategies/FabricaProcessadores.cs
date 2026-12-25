using Tdl.Domain.Contracts;
using Tdl.Domain.Ports;

namespace Tdl.Application.Strategies;

/// <summary>
/// Fábrica que seleciona a estratégia adequada com base na extensão do arquivo.
/// </summary>
public static class FabricaProcessadores
{
    public static readonly string[] ExtensoesVideo = [".mkv", ".mp4", ".webm", ".avi", ".wmv"];
    public static readonly string[] ExtensoesLegenda = [".srt", ".ass", ".txt"];

    public static bool EhVideo(string caminho) =>
        ExtensoesVideo.Any(ext => caminho.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    public static bool EhLegenda(string caminho) =>
        ExtensoesLegenda.Any(ext => caminho.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    public static ProcessadorArquivoBase Criar(
        string filepath,
        Action<string> logCb,
        Action<int, int> progressCb,
        Func<string, bool> askOverwriteCb,
        Func<bool> isRunningCb,
        ITradutor engine,
        ICacheTraducaoPort cache,
        ILeitorLegendasPort leitorLegendas,
        Func<string, IEscudoTagsPort> criarEscudo,
        IManipuladorMidiaPort manipuladorMidia,
        Func<string, string, bool, Action<string>, ITranscritor>? criarTranscritor = null,
        Func<string, bool>? askWhisperCb = null,
        Func<string, string, string>? askOutputFormatCb = null,
        Func<bool>? askDependenciesCb = null,
        string? outputDir = null,
        ConfiguracaoPipeline? config = null,
        string politicaFormatoPreferencia = "perguntar")
    {
        if (EhVideo(filepath))
        {
            return new ProcessadorVideo(
                logCb, progressCb, askOverwriteCb, isRunningCb, engine, cache, leitorLegendas, criarEscudo,
                manipuladorMidia, criarTranscritor, askWhisperCb, askOutputFormatCb, askDependenciesCb,
                outputDir, config, politicaFormatoPreferencia);
        }

        if (EhLegenda(filepath))
        {
            return new ProcessadorLegendaAvulsa(
                logCb, progressCb, askOverwriteCb, isRunningCb, engine, cache, leitorLegendas, criarEscudo,
                outputDir, config);
        }

        throw new NotSupportedException($"Formato não suportado pela Fábrica: {filepath}");
    }
}
