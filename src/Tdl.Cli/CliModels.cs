using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tdl.Application.Diagnostics;

namespace Tdl.Cli;

/// <summary>
/// Metadados estruturados emitidos em JSON/texto pelo modo headless da CLI.
/// </summary>
public sealed record ResultadoExecucaoCli(
    string Status,
    int ExitCode,
    string InputPath,
    string? OutputVideoPath,
    string? OutputSubtitlePath,
    string? SourceLangDetected,
    string TargetLang,
    string? AnimeTitleUsed,
    int GlossaryTermsCount,
    bool UsedWhisperTranscription,
    double ElapsedSeconds,
    string? ErrorMessage = null);

/// <summary>
/// Argumentos tipados parseados sem reflexão para execução 100% Native AOT.
/// </summary>
public sealed class CliOptions
{
    public bool Headless { get; set; }
    public bool Check { get; set; }
    public bool FeedGlossary { get; set; }
    public bool ShowHelp { get; set; }
    public string? Input { get; set; }
    public string? OutputDir { get; set; }
    public string Src { get; set; } = "auto";
    public string Dest { get; set; } = "pt";
    public string? AnimeTitle { get; set; }
    public int? AnilistId { get; set; }
    public bool SkipIfTargetExists { get; set; }
    public bool KeepExternalSub { get; set; }
    public bool EnableWhisper { get; set; }
    public bool ForceWhisper { get; set; }
    public string WhisperDevice { get; set; } = "auto";
    public bool DownloadGpuRuntime { get; set; }
    public string Provider { get; set; } = "google";
    public string Model { get; set; } = string.Empty;
    public bool Overwrite { get; set; }
    public bool JsonOutput { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    WriteIndented = false)]
[JsonSerializable(typeof(ResultadoExecucaoCli))]
[JsonSerializable(typeof(ResultadoDiagnosticoCli))]
public sealed partial class TdlCliJsonContext : JsonSerializerContext
{
    public static readonly TdlCliJsonContext Relaxed = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    });
}
