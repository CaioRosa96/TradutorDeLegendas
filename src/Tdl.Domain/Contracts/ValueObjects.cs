namespace Tdl.Domain.Contracts;

/// <summary>
/// Resultado imutável da tradução de uma linha individual alinhado pelo identificador original.
/// </summary>
public sealed record ResultadoTraducaoLinha(
    int IdLinha,
    string TextoTraduzido,
    bool Sucesso,
    bool OrigemCache = false,
    bool UsouFallback = false,
    string? Erro = null);

/// <summary>
/// Configuração imutável de execução do pipeline de processamento.
/// </summary>
public sealed record ConfiguracaoPipeline(
    string IdiomaDestino = "pt",
    string IdiomaOrigem = "auto",
    string PoliticaSobrescrita = "perguntar",
    string FormatoSaidaVideo = "converter_mkv",
    bool ManterLegendaExterna = false,
    bool HabilitarWhisper = false,
    bool ForcarWhisper = false,
    string ModeloWhisperPadrao = "small",
    string ProvedorTraducao = "google",
    string ModeloTraducao = "",
    string AceleracaoWhisper = "auto",
    bool BaixarRuntimeGpu = false);

/// <summary>
/// Metadados imutáveis de uma trilha de vídeo, áudio ou legenda em um contêiner multimídia.
/// </summary>
public sealed record TrilhaMidia(
    int Id,
    string Tipo,
    string Idioma = "und",
    string Codec = "",
    string Formato = "",
    string Nome = "");

/// <summary>
/// Estado operacional do motor local de transcrição de áudio.
/// </summary>
public enum StatusWhisper
{
    Pronto,
    NaoInstalado,
    Erro,
}

/// <summary>
/// Metadados da legenda .srt produzida por um motor de transcrição.
/// </summary>
public sealed record ResultadoTranscricao(
    string CaminhoSrt,
    string IdiomaDetectado,
    double DuracaoSegundos = 0.0);

/// <summary>
/// Capacidades e memória de vídeo da GPU detectada.
/// </summary>
public sealed record InfoGpu(
    bool Disponivel,
    string Fabricante,
    string Nome,
    int VramTotalMb,
    int VramLivreMb,
    bool VramEstimada = false,
    bool SuportaVulkan = false,
    bool SuportaCuda = false,
    string ComputeCap = "");

/// <summary>
/// Perfil consolidado de hardware e características acústicas usado na recomendação de modelo Whisper.
/// </summary>
public sealed record PerfilHardwareMidia(
    double DuracaoSegundos = 0.0,
    string IdiomaAudio = "und",
    int CanaisAudio = 2,
    bool PossuiFundoMusical = false,
    double ProporcaoSilencio = 0.0,
    double RamLivreGb = 8.0,
    int NucleosCpu = 4,
    string GpuNome = "",
    string GpuFabricante = "",
    int VramTotalMb = 0,
    int VramLivreMb = 0,
    bool VramEstimada = false,
    bool PodeUsarGpu = false,
    string MotivoGpu = "diag_gpu_nao_detectada");

/// <summary>
/// Diagnóstico do arquivo de mídia e recomendação do modelo Whisper.
/// </summary>
public sealed record DiagnosticoAudioWhisper(
    string ModeloRecomendado,
    string? ModeloAlternativo,
    double DuracaoSegundos,
    string IdiomaAudio,
    int CanaisAudio,
    bool PossuiFundoMusical,
    double ProporcaoSilencio,
    double RamLivreGb,
    int NucleosCpu,
    string ChaveMotivo,
    string GpuNome = "",
    string GpuFabricante = "",
    int VramTotalMb = 0,
    int VramLivreMb = 0,
    bool VramEstimada = false,
    bool PodeUsarGpu = false,
    string MotivoGpu = "diag_gpu_nao_detectada");

/// <summary>
/// Estado de detecção das dependências externas (MKVToolNix e FFmpeg).
/// </summary>
public sealed record StatusDependencias(
    bool MkvToolNixOk,
    bool FfmpegOk,
    string CaminhoMkvToolNix,
    string CaminhoFfmpeg);
