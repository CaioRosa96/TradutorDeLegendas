using System.Text.Json;
using System.Text.Json.Serialization;
using Tdl.Adapters.Media.Locator;
using Tdl.Adapters.Media.Processes;
using Tdl.Domain.Contracts;
using Tdl.Domain.Localization;
using Tdl.Domain.Ports;

namespace Tdl.Adapters.Media.Containers;

public sealed record MkvContainerProperties(
    [property: JsonPropertyName("duration")] long? Duration);

public sealed record MkvContainerInfo(
    [property: JsonPropertyName("properties")] MkvContainerProperties? Properties);

public sealed record MkvTrackProperties(
    [property: JsonPropertyName("codec_id")] string? CodecId,
    [property: JsonPropertyName("language")] string? Language,
    [property: JsonPropertyName("track_name")] string? TrackName,
    [property: JsonPropertyName("audio_channels")] int? AudioChannels);

public sealed record MkvTrack(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("codec")] string? Codec,
    [property: JsonPropertyName("properties")] MkvTrackProperties? Properties);

public sealed record MkvMergeJson(
    [property: JsonPropertyName("container")] MkvContainerInfo? Container,
    [property: JsonPropertyName("tracks")] List<MkvTrack>? Tracks);

[JsonSerializable(typeof(MkvMergeJson))]
public sealed partial class MkvMergeJsonContext : JsonSerializerContext;

/// <summary>
/// Adaptador de inspeção, extração e multiplexação multi-contêiner (.mkv, .mp4, .webm, .avi, .wmv)
/// isolando MKVToolNix e FFmpeg atrás de fronteira de subprocesso com Windows Job Objects.
/// </summary>
public sealed class AdaptadorMkvToolNixFfmpeg : IManipuladorMidiaPort
{
    private static readonly (string Ext, string[] Keywords)[] FormatosLegenda =
    [
        (".ass", ["ass", "substation", "s_text/ass"]),
        (".srt", ["srt", "s_text/utf8", "subrip", "mov_text", "tx3g", "webvtt", "wvtt", "s_text/webvtt"]),
    ];

    private static readonly (string Ext, string[] Keywords)[] FormatosAudio =
    [
        (".wav", ["pcm", "a_pcm"]),
        (".flac", ["flac", "a_flac"]),
        (".mp3", ["mp3", "mpeg/l3", "a_mpeg/l3"]),
        (".ogg", ["vorbis", "a_vorbis"]),
        (".opus", ["opus", "a_opus"]),
        (".aac", ["aac", "a_aac"]),
        (".ac3", ["ac3", "eac3", "a_ac3", "a_eac3"]),
    ];

    private static readonly string[] ExtensoesSemProbeMkv = [".mp4", ".webm", ".avi", ".wmv"];

    private readonly LocalizadorFerramentasMidia _localizador;

    public AdaptadorMkvToolNixFfmpeg(LocalizadorFerramentasMidia localizador)
    {
        _localizador = localizador;
    }

    public bool DependenciasDisponiveis() => _localizador.CheckDependencies();

    public string? ObterCaminhoMkvToolNix() =>
        _localizador.CheckDependencies() ? _localizador.ObterPastaMkvToolNix() : null;

    public string? ObterCaminhoFfmpeg() => _localizador.ObterCaminhoFfmpeg();

    public static string? DetectarFormatoLegenda(string? codec, string? codecId)
    {
        var busca = $"{codec} {codecId}".ToLowerInvariant();
        foreach (var (ext, keywords) in FormatosLegenda)
        {
            if (keywords.Any(k => busca.Contains(k, StringComparison.Ordinal)))
                return ext;
        }
        return null;
    }

    public static string DetectarFormatoAudio(string? codec, string? codecId)
    {
        var busca = $"{codec} {codecId}".ToLowerInvariant();
        foreach (var (ext, keywords) in FormatosAudio)
        {
            if (keywords.Any(k => busca.Contains(k, StringComparison.Ordinal)))
                return ext;
        }
        return ".mka";
    }

    public MkvMergeJson InspecionarContainer(string caminhoArquivo)
    {
        var (mkvMerge, _) = _localizador.ObterBinariosMkv();
        var res = ExecutorProcessoExterno.Executar(mkvMerge, ["-J", caminhoArquivo], TimeSpan.FromSeconds(30));
        if (res.ExitCode != 0)
            throw new InvalidOperationException($"mkvmerge -J falhou ({res.ExitCode}): {res.StdErr.Trim()}");

        return JsonSerializer.Deserialize(res.StdOut, MkvMergeJsonContext.Default.MkvMergeJson)
            ?? throw new InvalidOperationException("Saída JSON vazia retornada por mkvmerge -J.");
    }

    public IReadOnlyList<TrilhaMidia> ListarTrilhas(string arquivo)
    {
        if (!DependenciasDisponiveis())
            return [];

        try
        {
            var info = InspecionarContainer(arquivo);
            var lista = new List<TrilhaMidia>();
            foreach (var t in info.Tracks ?? [])
            {
                var tipo = t.Type ?? string.Empty;
                var codec = t.Codec ?? string.Empty;
                var codecId = t.Properties?.CodecId ?? string.Empty;
                var lang = string.IsNullOrWhiteSpace(t.Properties?.Language) ? "und" : t.Properties.Language.ToLowerInvariant();
                var formato = tipo switch
                {
                    "subtitles" => DetectarFormatoLegenda(codec, codecId) ?? string.Empty,
                    "audio" => DetectarFormatoAudio(codec, codecId),
                    _ => string.Empty,
                };
                lista.Add(new TrilhaMidia(t.Id, tipo, lang, codec, formato, t.Properties?.TrackName ?? string.Empty));
            }
            return lista;
        }
        catch (Exception)
        {
            return [];
        }
    }

    public IReadOnlyList<string> ListarIdiomasLegendas(IReadOnlyList<string> arquivos)
    {
        if (!DependenciasDisponiveis())
            return [];

        var idiomas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var arq in arquivos)
        {
            try
            {
                var info = InspecionarContainer(arq);
                var encontrouLegenda = false;
                var idiomasAudio = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in info.Tracks ?? [])
                {
                    var lang = (t.Properties?.Language ?? "und").ToLowerInvariant();
                    if (t.Type == "subtitles" && DetectarFormatoLegenda(t.Codec, t.Properties?.CodecId) is not null)
                    {
                        idiomas.Add(lang);
                        encontrouLegenda = true;
                    }
                    else if (t.Type == "audio")
                    {
                        idiomasAudio.Add(lang);
                    }
                }
                if (!encontrouLegenda)
                    idiomas.UnionWith(idiomasAudio);
            }
            catch (Exception)
            {
            }
        }

        return idiomas.OrderBy(static s => s, StringComparer.Ordinal).ToList();
    }

    public HashSet<string> IdentificarVideosSemLegenda(IReadOnlyList<string> arquivos)
    {
        var semLegenda = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!DependenciasDisponiveis())
            return semLegenda;

        foreach (var arq in arquivos)
        {
            try
            {
                var info = InspecionarContainer(arq);
                var temLegenda = (info.Tracks ?? []).Any(t =>
                    t.Type == "subtitles" && DetectarFormatoLegenda(t.Codec, t.Properties?.CodecId) is not null);
                if (!temLegenda)
                    semLegenda.Add(arq);
            }
            catch (Exception)
            {
                if (ExtensoesSemProbeMkv.Any(ext => arq.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                    semLegenda.Add(arq);
            }
        }

        return semLegenda;
    }

    public (string CaminhoLegenda, string IdiomaReal) ExtrairLegenda(
        string video,
        string pastaDestino,
        string? idiomaPreferido,
        Action<string> logger)
    {
        logger("Analisando estrutura do vídeo MKV...");
        MkvMergeJson info;
        try
        {
            info = InspecionarContainer(video);
        }
        catch (Exception ex)
        {
            if (!video.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Nenhuma legenda (.ass ou .srt) encontrada neste vídeo.", ex);
            throw new InvalidOperationException($"Erro ao ler MKV (Verifique dependências): {ex.Message}", ex);
        }

        var (trackId, selectedExt, idiomaReal) = SelecionarTrilha(info, idiomaPreferido, "subtitles");
        if (trackId is null)
            throw new InvalidOperationException("Nenhuma legenda (.ass ou .srt) encontrada neste MKV.");

        var pref = (idiomaPreferido ?? string.Empty).Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(pref) && pref != "auto" && pref != idiomaReal)
            logger($"[AVISO] Idioma '{pref}' ausente neste vídeo; usando a faixa '{idiomaReal}'.");

        var nomeBase = Path.GetFileNameWithoutExtension(video);
        var caminhoExtraido = Path.Combine(pastaDestino, $"{nomeBase}_ORIGINAL{selectedExt}");
        logger("Extraindo trilha original para processamento...");

        if (!video.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase))
        {
            var ffmpeg = _localizador.ObterCaminhoFfmpeg();
            if (!string.IsNullOrEmpty(ffmpeg))
            {
                var subIds = (info.Tracks ?? []).Where(t => t.Type == "subtitles").Select(t => t.Id).ToList();
                var subIdx = subIds.IndexOf(trackId.Value);
                var mapas = subIdx >= 0 ? new[] { $"0:s:{subIdx}", $"0:{trackId.Value}" } : [$"0:{trackId.Value}"];
                foreach (var mapa in mapas)
                {
                    var resFf = ExecutorProcessoExterno.Executar(ffmpeg, ["-y", "-i", video, "-map", mapa, caminhoExtraido], TimeSpan.FromMinutes(5));
                    if (resFf.ExitCode == 0)
                        return (caminhoExtraido, idiomaReal);
                }
                throw new InvalidOperationException("Nenhuma legenda compatível pôde ser extraída deste vídeo.");
            }
        }

        var (_, mkvExtract) = _localizador.ObterBinariosMkv();
        var res = ExecutorProcessoExterno.Executar(mkvExtract, ["tracks", video, $"{trackId.Value}:{caminhoExtraido}"], TimeSpan.FromMinutes(5));
        if (res.ExitCode is not (0 or 1))
        {
            var detalhe = string.IsNullOrWhiteSpace(res.StdErr) ? $"Código de saída {res.ExitCode}" : res.StdErr.Trim();
            throw new InvalidOperationException($"Erro ao extrair trilha do MKV: {detalhe}");
        }

        return (caminhoExtraido, idiomaReal);
    }

    public (string CaminhoAudio, string IdiomaReal) ExtrairAudio(
        string video,
        string pastaDestino,
        string? idiomaPreferido,
        Action<string> logger)
    {
        logger("Analisando trilhas de áudio do vídeo MKV...");
        MkvMergeJson? info = null;
        try
        {
            info = InspecionarContainer(video);
        }
        catch (Exception ex)
        {
            if (video.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Erro ao ler MKV (Verifique dependências): {ex.Message}", ex);
        }

        int trackId;
        string selectedExt;
        string idiomaReal;
        string mapaAudio;

        if (info is not null)
        {
            var sel = SelecionarTrilha(info, idiomaPreferido, "audio");
            if (sel.TrackId is null)
                throw new InvalidOperationException("Nenhuma trilha de áudio encontrada neste MKV.");
            trackId = sel.TrackId.Value;
            selectedExt = sel.Ext;
            idiomaReal = sel.Idioma;
            mapaAudio = $"0:{trackId}";
        }
        else
        {
            trackId = 0;
            selectedExt = ".wav";
            var prefLimpo = (idiomaPreferido ?? string.Empty).Trim().ToLowerInvariant();
            idiomaReal = !string.IsNullOrEmpty(prefLimpo) && prefLimpo != "auto" ? prefLimpo : "und";
            mapaAudio = "0:a:0";
        }

        var nomeBase = Path.GetFileNameWithoutExtension(video);
        var ffmpeg = _localizador.ObterCaminhoFfmpeg();
        if (!string.IsNullOrEmpty(ffmpeg))
        {
            var saidaWav = Path.Combine(pastaDestino, $"{nomeBase}_ORIGINAL_AUDIO.wav");
            logger("Extraindo e convertendo áudio para WAV 16 kHz mono (FFmpeg)...");
            string[] args =
            [
                "-y", "-i", video,
                "-map", mapaAudio,
                "-vn", "-af", "highpass=f=100,lowpass=f=7500,dynaudnorm",
                "-ar", "16000", "-ac", "1", "-c:a", "pcm_s16le",
                saidaWav,
            ];
            var resFf = ExecutorProcessoExterno.Executar(ffmpeg, args, TimeSpan.FromMinutes(15));
            if (resFf.ExitCode != 0)
            {
                var detalhe = string.IsNullOrWhiteSpace(resFf.StdErr) ? $"Código de saída {resFf.ExitCode}" : resFf.StdErr.Trim();
                throw new InvalidOperationException($"Erro ao converter áudio com FFmpeg: {detalhe}");
            }
            return (saidaWav, idiomaReal);
        }

        var saidaRaw = Path.Combine(pastaDestino, $"{nomeBase}_ORIGINAL_AUDIO{selectedExt}");
        logger("Extraindo trilha de áudio original para transcrição...");
        var (_, mkvExtract) = _localizador.ObterBinariosMkv();
        var res = ExecutorProcessoExterno.Executar(mkvExtract, ["tracks", video, $"{trackId}:{saidaRaw}"], TimeSpan.FromMinutes(15));
        if (res.ExitCode is not (0 or 1))
        {
            var detalhe = string.IsNullOrWhiteSpace(res.StdErr) ? $"Código de saída {res.ExitCode}" : res.StdErr.Trim();
            throw new InvalidOperationException($"Erro ao extrair áudio do MKV: {detalhe}");
        }
        return (saidaRaw, idiomaReal);
    }

    public string EmbutirLegenda(
        string video,
        string legenda,
        string saida,
        string idiomaDestino,
        Action<string> logger)
    {
        var (codigoMkv, nomeTrilha) = Idiomas.DestinoParaMkv(idiomaDestino);
        logger($"Criando novo contêiner de vídeo ({Path.GetFileName(saida)})...");

        if (saida.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || saida.EndsWith(".webm", StringComparison.OrdinalIgnoreCase))
        {
            var ffmpeg = _localizador.ObterCaminhoFfmpeg()
                ?? throw new InvalidOperationException("FFmpeg não encontrado para multiplexar contêiner .mp4/.webm.");
            var codecSub = saida.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? "mov_text" : "webvtt";
            var resFf = ExecutarMuxFfmpeg(ffmpeg, video, legenda, saida, codecSub, codigoMkv, nomeTrilha);
            if (resFf.ExitCode != 0)
            {
                RemoverSaidaParcial(saida);
                var detalhe = string.IsNullOrWhiteSpace(resFf.StdErr) ? $"Código de saída {resFf.ExitCode}" : resFf.StdErr.Trim();
                throw new InvalidOperationException($"Erro ao embutir legenda no contêiner {Path.GetExtension(saida)}: {detalhe}");
            }
            return saida;
        }

        var (mkvMerge, _) = _localizador.ObterBinariosMkv();
        string[] args =
        [
            "-o", saida,
            video,
            "--default-track-flag", "0:yes",
            "--language", $"0:{codigoMkv}",
            "--track-name", $"0:{nomeTrilha}",
            legenda,
        ];

        var res = ExecutorProcessoExterno.Executar(mkvMerge, args, TimeSpan.FromSeconds(600));
        if (res.ExitCode is not (0 or 1))
        {
            if (!video.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase))
            {
                var ffmpeg = _localizador.ObterCaminhoFfmpeg();
                if (!string.IsNullOrEmpty(ffmpeg))
                {
                    var codecSub = legenda.EndsWith(".ass", StringComparison.OrdinalIgnoreCase) ? "ass" : "srt";
                    var resFb = ExecutarMuxFfmpeg(ffmpeg, video, legenda, saida, codecSub, codigoMkv, nomeTrilha);
                    if (resFb.ExitCode == 0)
                        return saida;
                }
            }

            RemoverSaidaParcial(saida);
            var detalhe = string.IsNullOrWhiteSpace(res.StdErr) ? $"Código de saída {res.ExitCode}" : res.StdErr.Trim();
            throw new InvalidOperationException($"Erro ao embutir a legenda traduzida no MKV final: {detalhe}");
        }

        if (res.ExitCode == 1)
            logger("[AVISO] mkvmerge concluiu a multiplexação com alertas (warnings).");

        return saida;
    }

    private static ResultadoProcesso ExecutarMuxFfmpeg(
        string ffmpegBin,
        string video,
        string legenda,
        string saida,
        string codecLegenda,
        string codigoMkv,
        string nomeTrilha)
    {
        string[] args =
        [
            "-y",
            "-i", video,
            "-i", legenda,
            "-map", "0:v",
            "-map", "0:a?",
            "-map", "1:0",
            "-c:v", "copy",
            "-c:a", "copy",
            "-c:s", codecLegenda,
            "-metadata:s:s:0", $"language={codigoMkv}",
            "-metadata:s:s:0", $"title={nomeTrilha}",
            "-disposition:s:0", "default",
            saida,
        ];
        return ExecutorProcessoExterno.Executar(ffmpegBin, args, TimeSpan.FromSeconds(600));
    }

    private static (int? TrackId, string Ext, string Idioma) SelecionarTrilha(
        MkvMergeJson info,
        string? idiomaPreferido,
        string tipoAlvo)
    {
        int? fallbackId = null;
        var fallbackExt = tipoAlvo == "subtitles" ? ".ass" : ".mka";
        var fallbackLang = "und";

        foreach (var t in info.Tracks ?? [])
        {
            if (t.Type != tipoAlvo)
                continue;

            var ext = tipoAlvo == "subtitles"
                ? DetectarFormatoLegenda(t.Codec, t.Properties?.CodecId)
                : DetectarFormatoAudio(t.Codec, t.Properties?.CodecId);
            if (ext is null)
                continue;

            var lang = string.IsNullOrWhiteSpace(t.Properties?.Language) ? "und" : t.Properties.Language.ToLowerInvariant();
            if (fallbackId is null)
            {
                fallbackId = t.Id;
                fallbackExt = ext;
                fallbackLang = lang;
            }

            if (!string.IsNullOrWhiteSpace(idiomaPreferido) && string.Equals(lang, idiomaPreferido.Trim(), StringComparison.OrdinalIgnoreCase))
                return (t.Id, ext, lang);
        }

        return (fallbackId, fallbackExt, fallbackLang);
    }

    private static void RemoverSaidaParcial(string caminho)
    {
        if (File.Exists(caminho))
        {
            try
            {
                File.Delete(caminho);
            }
            catch (IOException)
            {
            }
        }
    }
}
