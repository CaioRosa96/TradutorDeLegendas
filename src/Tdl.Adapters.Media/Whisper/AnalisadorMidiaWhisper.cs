using System.Globalization;
using System.Text.RegularExpressions;
using Tdl.Adapters.Media.Containers;
using Tdl.Adapters.Media.Hardware;
using Tdl.Adapters.Media.Locator;
using Tdl.Adapters.Media.Processes;
using Tdl.Domain.Contracts;
using Tdl.Domain.Ports;
using Tdl.Domain.Whisper;

namespace Tdl.Adapters.Media.Whisper;

/// <summary>
/// Inspeciona metadados de áudio (mkvmerge -J) e densidade acústica (ffmpeg silencedetect)
/// para recomendar o modelo Whisper ideal.
/// </summary>
public sealed partial class AnalisadorMidiaWhisper
{
    private readonly LocalizadorFerramentasMidia _localizador;
    private readonly AdaptadorMkvToolNixFfmpeg _midia;
    private readonly IDetectorHardwareGpuPort _detectorGpu;

    public AnalisadorMidiaWhisper(
        LocalizadorFerramentasMidia localizador,
        AdaptadorMkvToolNixFfmpeg midia,
        IDetectorHardwareGpuPort detectorGpu)
    {
        _localizador = localizador;
        _midia = midia;
        _detectorGpu = detectorGpu;
    }

    public DiagnosticoAudioWhisper AnalisarArquivo(string caminhoArquivo)
    {
        var (ramLivreGb, nucleosCpu) = ConsultaMemoriaWin32.ObterRecursosSistema();
        var (duracaoS, idioma, canais) = InspecionarMetadados(caminhoArquivo);
        var (possuiFundo, propSilencio) = AnalisarAcusticaFfmpeg(caminhoArquivo, duracaoS);
        var infoGpu = _detectorGpu.Detectar();
        var podeGpu = infoGpu.Disponivel && (infoGpu.SuportaVulkan || infoGpu.SuportaCuda);

        var perfilInicial = new PerfilHardwareMidia(
            DuracaoSegundos: duracaoS,
            IdiomaAudio: idioma,
            CanaisAudio: canais,
            PossuiFundoMusical: possuiFundo,
            ProporcaoSilencio: propSilencio,
            RamLivreGb: ramLivreGb,
            NucleosCpu: nucleosCpu,
            GpuNome: infoGpu.Nome,
            GpuFabricante: infoGpu.Fabricante,
            VramTotalMb: infoGpu.VramTotalMb,
            VramLivreMb: infoGpu.VramLivreMb,
            VramEstimada: infoGpu.VramEstimada,
            PodeUsarGpu: podeGpu);

        var (modeloRec, modeloAlt, chaveMotivo) = ArvoreRecomendacaoWhisper.DecidirModeloPerfil(perfilInicial);
        var (cabeRec, motivoGpu) = _detectorGpu.CabeNaVram(modeloRec, infoGpu);

        return new DiagnosticoAudioWhisper(
            ModeloRecomendado: modeloRec,
            ModeloAlternativo: modeloAlt,
            DuracaoSegundos: duracaoS,
            IdiomaAudio: idioma,
            CanaisAudio: canais,
            PossuiFundoMusical: possuiFundo,
            ProporcaoSilencio: propSilencio,
            RamLivreGb: ramLivreGb,
            NucleosCpu: nucleosCpu,
            ChaveMotivo: chaveMotivo,
            GpuNome: infoGpu.Nome,
            GpuFabricante: infoGpu.Fabricante,
            VramTotalMb: infoGpu.VramTotalMb,
            VramLivreMb: infoGpu.VramLivreMb,
            VramEstimada: infoGpu.VramEstimada,
            PodeUsarGpu: cabeRec,
            MotivoGpu: motivoGpu);
    }

    private (double DuracaoS, string Idioma, int Canais) InspecionarMetadados(string caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho) || !File.Exists(caminho))
            return (0.0, "und", 2);

        try
        {
            var info = _midia.InspecionarContainer(caminho);
            var duracaoNs = info.Container?.Properties?.Duration ?? 0L;
            var duracaoS = duracaoNs > 0 ? Math.Round(duracaoNs / 1_000_000_000.0, 1) : 0.0;

            var trilhaAudio = info.Tracks?.FirstOrDefault(t => t.Type == "audio");
            var idioma = string.IsNullOrWhiteSpace(trilhaAudio?.Properties?.Language)
                ? "und"
                : trilhaAudio.Properties.Language.ToLowerInvariant();
            var canais = trilhaAudio?.Properties?.AudioChannels ?? 2;
            return (duracaoS, idioma, canais);
        }
        catch (Exception)
        {
            return (0.0, "und", 2);
        }
    }

    private (bool PossuiFundoMusical, double ProporcaoSilencio) AnalisarAcusticaFfmpeg(string caminho, double duracaoS)
    {
        var ffmpeg = _localizador.ObterCaminhoFfmpeg();
        if (string.IsNullOrEmpty(ffmpeg) || string.IsNullOrWhiteSpace(caminho) || !File.Exists(caminho))
            return (true, 0.10);

        var janela = duracaoS > 0 ? Math.Min(duracaoS, 30.0) : 30.0;
        try
        {
            string[] args =
            [
                "-hide_banner", "-nostats",
                "-t", janela.ToString("F1", CultureInfo.InvariantCulture),
                "-i", caminho,
                "-vn", "-af", "silencedetect=n=-32dB:d=0.35",
                "-f", "null", "-",
            ];
            var res = ExecutorProcessoExterno.Executar(ffmpeg, args, TimeSpan.FromSeconds(15));
            var saida = $"{res.StdErr}\n{res.StdOut}";

            var duracoes = PadraoSilenceDuration().Matches(saida)
                .Select(static m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
                .ToList();
            var totalSilencio = duracoes.Sum();

            var inicios = PadraoSilenceStart().Matches(saida)
                .Select(static m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
                .ToList();
            if (inicios.Count > duracoes.Count && inicios[^1] < janela)
                totalSilencio += Math.Max(0.0, janela - inicios[^1]);

            var proporcao = Math.Round(Math.Clamp(totalSilencio / Math.Max(janela, 1.0), 0.0, 1.0), 2);
            return (proporcao < 0.18, proporcao);
        }
        catch (Exception)
        {
            return (true, 0.10);
        }
    }

    [GeneratedRegex(@"silence_duration:\s*([0-9.]+)", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoSilenceDuration();

    [GeneratedRegex(@"silence_start:\s*([0-9.]+)", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoSilenceStart();
}
