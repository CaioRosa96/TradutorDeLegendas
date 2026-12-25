using Tdl.Domain.Contracts;
using Tdl.Domain.Localization;
using Tdl.Domain.Ports;

namespace Tdl.Application.Strategies;

/// <summary>
/// Estratégia de processamento para contêineres de vídeo (.mkv, .mp4, .webm, .avi, .wmv) com fallback ASR opcional.
/// </summary>
public sealed class ProcessadorVideo : ProcessadorArquivoBase
{
    private readonly IManipuladorMidiaPort _midia;
    private readonly Func<string, string, bool, Action<string>, ITranscritor>? _criarTranscritor;
    private readonly string _politicaFormatoPreferencia;

    public ProcessadorVideo(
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
        : base(logCb, progressCb, askOverwriteCb, isRunningCb, engine, cache, leitorLegendas, criarEscudo,
            askWhisperCb, askOutputFormatCb, askDependenciesCb, outputDir, config)
    {
        _midia = manipuladorMidia;
        _criarTranscritor = criarTranscritor;
        _politicaFormatoPreferencia = politicaFormatoPreferencia;
    }

    protected override async Task<(string? ArquivoTrabalho, string? IdiomaReal)> PrepareAsync(
        string origem,
        string idiomaOrigem,
        CancellationToken ct)
    {
        TranscritoPorIa = false;

        if (!_midia.DependenciasDisponiveis())
        {
            if (AskDependencies is not null)
            {
                Log("[AVISO] MKVToolNix não encontrado. Aguardando configuração pelo usuário...");
                if (!AskDependencies())
                {
                    Log("[AVISO] Processamento abortado. MKVToolNix não configurado.");
                    return (null, null);
                }
            }
            if (!_midia.DependenciasDisponiveis())
            {
                Log("[AVISO] Processamento abortado. MKVToolNix não encontrado.");
                return (null, null);
            }
        }

        var destinoDir = !string.IsNullOrWhiteSpace(OutputDir) ? OutputDir : (Path.GetDirectoryName(origem) ?? string.Empty);
        GarantirDiretorioExiste(destinoDir);

        var forcarWhisper = Config?.ForcarWhisper ?? false;
        if (!forcarWhisper)
        {
            Log($"[Etapa 1/3] Extração de Mídia via MKVToolNix (Idioma: {(string.IsNullOrEmpty(idiomaOrigem) ? "Qualquer" : idiomaOrigem)})");
            try
            {
                var (caminhoExtraido, idiomaReal) = _midia.ExtrairLegenda(origem, destinoDir, idiomaOrigem, Log);
                return (caminhoExtraido, idiomaReal);
            }
            catch (InvalidOperationException)
            {
                var decisao = AvaliarAcionamentoWhisper(origem);
                if (decisao == DecisaoWhisper.Recusado)
                    return (null, null);
                if (decisao == DecisaoWhisper.Desativado)
                    throw;
            }
            catch (ArgumentException)
            {
                var decisao = AvaliarAcionamentoWhisper(origem);
                if (decisao == DecisaoWhisper.Recusado)
                    return (null, null);
                if (decisao == DecisaoWhisper.Desativado)
                    throw;
            }
        }

        TranscritoPorIa = true;
        return await TranscreverAudioAsync(origem, destinoDir, idiomaOrigem, ct).ConfigureAwait(false);
    }

    private enum DecisaoWhisper
    {
        Autorizado,
        Recusado,
        Desativado,
    }

    private DecisaoWhisper AvaliarAcionamentoWhisper(string origem)
    {
        if (AskWhisper is not null)
        {
            var nome = Path.GetFileName(origem);
            Log($"[AVISO] Nenhuma legenda encontrada em '{nome}'. Aguardando permissão do usuário para IA local...");
            if (!AskWhisper(nome))
            {
                Log("-> Transcrição por IA local recusada pelo usuário. Vídeo pulado.");
                return DecisaoWhisper.Recusado;
            }
            Log("[INFO] Permissão concedida. Acionando transcrição de áudio via IA local (Whisperfile)...");
            return DecisaoWhisper.Autorizado;
        }

        if (Config?.HabilitarWhisper == true)
        {
            Log("[INFO] Acionando transcrição de áudio via IA local (Whisperfile)...");
            return DecisaoWhisper.Autorizado;
        }

        Log("[AVISO] Vídeo sem legendas embutidas e transcrição de áudio desativada.");
        return DecisaoWhisper.Desativado;
    }

    private async Task<(string? ArquivoTrabalho, string? IdiomaReal)> TranscreverAudioAsync(
        string origem,
        string destinoDir,
        string idiomaOrigem,
        CancellationToken ct)
    {
        if (_criarTranscritor is null)
            throw new InvalidOperationException("Transcrição de áudio autorizada, mas nenhuma fábrica Whisper foi configurada.");

        var modelo = Config?.ModeloWhisperPadrao ?? "small";
        var aceleracao = Config?.AceleracaoWhisper ?? "auto";
        var baixarRt = Config?.BaixarRuntimeGpu ?? false;

        var motor = _criarTranscritor(modelo, aceleracao, baixarRt, Log);
        if (!motor.EstaDisponivel())
            throw new InvalidOperationException("Transcrição de áudio autorizada, mas o binário Whisperfile não foi encontrado em bin/ ou mkvtoolnix/.");

        var (caminhoAudio, idiomaTrilha) = _midia.ExtrairAudio(origem, destinoDir, idiomaOrigem, Log);
        var idiomaEfetivo = idiomaTrilha;
        if (idiomaTrilha is "und" or "auto" or "" && idiomaOrigem is not "auto" and not "und" and not "")
            idiomaEfetivo = idiomaOrigem;

        try
        {
            Log($"Transcrevendo áudio via Whisperfile (Idioma: {(string.IsNullOrEmpty(idiomaEfetivo) ? "auto" : idiomaEfetivo)})...");
            var resultado = await motor.TranscreverAsync(caminhoAudio, idiomaEfetivo, ct).ConfigureAwait(false);
            var nomeBase = Path.GetFileNameWithoutExtension(origem);
            var caminhoSrtOriginal = Path.Combine(destinoDir, $"{nomeBase}_ORIGINAL.srt");

            if (!string.Equals(Path.GetFullPath(resultado.CaminhoSrt), Path.GetFullPath(caminhoSrtOriginal), StringComparison.OrdinalIgnoreCase))
                File.Move(resultado.CaminhoSrt, caminhoSrtOriginal, overwrite: true);

            Log($"Transcrição concluída em {resultado.DuracaoSegundos}s.");
            return (caminhoSrtOriginal, idiomaEfetivo);
        }
        finally
        {
            if (!string.IsNullOrEmpty(caminhoAudio) && File.Exists(caminhoAudio))
            {
                try
                {
                    File.Delete(caminhoAudio);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    protected override bool ShouldSkipIfSameLanguage() => !TranscritoPorIa;

    protected override void CleanupTemporary(string arqTrabalho)
    {
        if (!string.IsNullOrEmpty(arqTrabalho)
            && arqTrabalho.Contains("_ORIGINAL", StringComparison.Ordinal)
            && File.Exists(arqTrabalho))
        {
            try
            {
                File.Delete(arqTrabalho);
            }
            catch (IOException)
            {
            }
        }
    }

    private string ResolverPoliticaSaidaVideo(string origem)
    {
        var extVideo = Path.GetExtension(origem).ToLowerInvariant();
        if (extVideo == ".mkv")
            return "converter_mkv";

        if (Config?.FormatoSaidaVideo is "converter_mkv" or "manter_original")
            return Config.FormatoSaidaVideo;

        var politica = _politicaFormatoPreferencia;
        if (politica == "perguntar" && AskOutputFormat is not null)
            politica = AskOutputFormat(Path.GetFileName(origem), extVideo);

        return politica is "converter_mkv" or "manter_original" ? politica : "converter_mkv";
    }

    public override CaminhosSaida GetOutputPaths(string origem, string idiomaDestino, string arqTrabalho)
    {
        var destinoDir = !string.IsNullOrWhiteSpace(OutputDir) ? OutputDir : (Path.GetDirectoryName(origem) ?? string.Empty);
        GarantirDiretorioExiste(destinoDir);

        var nomeBase = Path.GetFileName(arqTrabalho);
        var extTrabalho = Path.GetExtension(nomeBase).TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(extTrabalho) || extTrabalho is "mkv" or "mp4" or "webm" or "avi" or "wmv")
            extTrabalho = "srt";

        var nomeSemExt = Path.GetFileNameWithoutExtension(nomeBase).Replace("_ORIGINAL", string.Empty, StringComparison.Ordinal);
        var extVideo = Path.GetExtension(origem).ToLowerInvariant();
        if (string.IsNullOrEmpty(extVideo))
            extVideo = ".mkv";

        var sufixo = (Idiomas.NormalizarDestino(idiomaDestino) ?? Idiomas.ParaGoogle(idiomaDestino)).ToUpperInvariant();
        var politica = ResolverPoliticaSaidaVideo(origem);

        string? caminhoVideo;
        if (politica == "manter_original" && extVideo != ".mkv")
        {
            if (extVideo is ".mp4" or ".webm")
            {
                extTrabalho = "srt";
                caminhoVideo = Path.Combine(destinoDir, $"{nomeSemExt}_{sufixo}{extVideo}");
            }
            else
            {
                extTrabalho = "srt";
                caminhoVideo = null;
            }
        }
        else
        {
            caminhoVideo = Path.Combine(destinoDir, $"{nomeSemExt}_{sufixo}.mkv");
        }

        var caminhoLegenda = Path.Combine(destinoDir, $"{nomeSemExt}_{sufixo}.{extTrabalho}");
        return new CaminhosSaida(caminhoLegenda, caminhoVideo);
    }

    protected override string GetTranslationMessage() => "[Etapa 2/3] Tradução via Motor Injetado";

    protected override void FinalizeOutput(
        string origem,
        string legendaTraduzida,
        CaminhosSaida caminhosSaida,
        string idiomaDestino,
        string arqTrabalho,
        bool manterLegenda)
    {
        Log("[Etapa 3/3] Multiplexação e Limpeza");
        if (!string.IsNullOrEmpty(caminhosSaida.Video))
            _midia.EmbutirLegenda(origem, legendaTraduzida, caminhosSaida.Video, idiomaDestino, Log);

        try
        {
            CleanupTemporary(arqTrabalho);
            if (string.IsNullOrEmpty(caminhosSaida.Video))
                Log("[INFO] Contêiner original mantido; legenda traduzida salva externamente ao lado do vídeo.");
            else if (!manterLegenda)
            {
                if (File.Exists(legendaTraduzida))
                    File.Delete(legendaTraduzida);
                Log("Lixo temporário de legendas limpo com sucesso.");
            }
            else
            {
                Log("Legenda traduzida mantida na pasta.");
            }
        }
        catch (Exception ex)
        {
            Log($"Aviso: Falha na limpeza: {ex.Message}");
        }
    }
}
