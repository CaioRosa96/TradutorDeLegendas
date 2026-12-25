using Tdl.Domain.Config;
using Tdl.Domain.Contracts;
using Tdl.Domain.Ports;
using Tdl.Domain.Versioning;

namespace Tdl.Application.Diagnostics;

public sealed record PermissoesDiagnostico(
    string DiretorioExecucao,
    bool EscritaExecucao,
    string DiretorioLogs,
    bool EscritaLogs);

public sealed record CacheDiagnostico(
    string Caminho,
    bool Ok,
    int SchemaVersion,
    string? Erro);

public sealed record ResultadoDiagnosticoCli(
    string Status,
    int ExitCode,
    string VersaoApp,
    bool MkvtoolnixDisponivel,
    string? MkvtoolnixCaminho,
    bool FfmpegDisponivel,
    string? FfmpegCaminho,
    InfoGpu Gpu,
    PermissoesDiagnostico Permissoes,
    CacheDiagnostico CacheSqlite,
    string? ErrorMessage = null);

/// <summary>
/// Autodiagnóstico estruturado do modo --check (dependências, GPU/VRAM, cache SQLite e permissões).
/// </summary>
public static class ServicoDiagnosticoSistema
{
    public static bool VerificarPermissaoEscrita(string diretorio)
    {
        if (string.IsNullOrWhiteSpace(diretorio))
            return false;

        try
        {
            Directory.CreateDirectory(diretorio);
            var sonda = Path.Combine(diretorio, $".sonda_escrita_{Environment.ProcessId}_{Environment.CurrentManagedThreadId}.tmp");
            File.WriteAllText(sonda, "ok");
            File.Delete(sonda);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static ResultadoDiagnosticoCli Executar(
        IManipuladorMidiaPort midia,
        IDetectorHardwareGpuPort detectorGpu,
        Func<(ICacheTraducaoPort Cache, string Caminho)> abrirCache,
        string diretorioExecucao,
        string diretorioLogs,
        Func<string, bool>? verificarEscrita = null)
    {
        var sonda = verificarEscrita ?? VerificarPermissaoEscrita;

        var mkvOk = midia.DependenciasDisponiveis();
        var mkvCaminho = mkvOk ? midia.ObterCaminhoMkvToolNix() : null;
        var ffmpegCaminho = midia.ObterCaminhoFfmpeg();
        var ffmpegOk = !string.IsNullOrEmpty(ffmpegCaminho);
        var infoGpu = detectorGpu.Detectar();

        var dirExec = Path.GetFullPath(diretorioExecucao);
        var dirLogs = Path.GetFullPath(diretorioLogs);
        var escritaExec = sonda(dirExec);
        var escritaLogs = sonda(dirLogs);
        var permissoes = new PermissoesDiagnostico(dirExec, escritaExec, dirLogs, escritaLogs);

        CacheDiagnostico cacheInfo;
        try
        {
            var (cache, caminhoDb) = abrirCache();
            var schemaVer = cache.ObterVersaoSchema();
            var ok = schemaVer == ConstantesPipeline.SchemaVersionCache;
            var erro = ok
                ? null
                : $"Versao de schema inesperada: {schemaVer} (esperado {ConstantesPipeline.SchemaVersionCache})";
            cacheInfo = new CacheDiagnostico(caminhoDb, ok, schemaVer, erro);
        }
        catch (Exception ex)
        {
            var fallbackPath = Environment.GetEnvironmentVariable("TRADUTOR_CACHE_DB") ?? "cache_traducoes.db";
            cacheInfo = new CacheDiagnostico(fallbackPath, false, 0, ex.Message);
        }

        var falhas = new List<string>();
        if (!escritaExec)
            falhas.Add($"Sem permissao de escrita no diretorio de execucao: {dirExec}");
        if (!escritaLogs)
            falhas.Add($"Sem permissao de escrita no diretorio de logs: {dirLogs}");
        if (!cacheInfo.Ok)
            falhas.Add($"Falha no cache SQLite: {cacheInfo.Erro}");

        var sucesso = falhas.Count == 0;
        return new ResultadoDiagnosticoCli(
            Status: sucesso ? "SUCESSO" : "ERRO_FATAL_ARQUIVO",
            ExitCode: sucesso ? (int)CodigoSaidaCli.Sucesso : (int)CodigoSaidaCli.ErroFatalArquivo,
            VersaoApp: InfoVersao.Numero,
            MkvtoolnixDisponivel: mkvOk,
            MkvtoolnixCaminho: mkvCaminho,
            FfmpegDisponivel: ffmpegOk,
            FfmpegCaminho: ffmpegCaminho,
            Gpu: infoGpu,
            Permissoes: permissoes,
            CacheSqlite: cacheInfo,
            ErrorMessage: sucesso ? null : string.Join("; ", falhas));
    }

    public static string FormatarRelatorio(ResultadoDiagnosticoCli diag)
    {
        var statusCab = diag.ExitCode == 0 ? "OK" : "FALHA";
        var resumoGpu = diag.Gpu.Disponivel
            ? $"{diag.Gpu.Nome} ({diag.Gpu.VramLivreMb}/{diag.Gpu.VramTotalMb} MB VRAM, Vulkan={diag.Gpu.SuportaVulkan})"
            : "AUSENTE (fallback CPU)";

        var linhas = new List<string>
        {
            $"TradutorLegendas26 Diagnostics [{statusCab}] - v{diag.VersaoApp}",
            $"  MKVToolNix : {(diag.MkvtoolnixDisponivel ? "DISPONIVEL" : "AUSENTE")}"
                + (string.IsNullOrEmpty(diag.MkvtoolnixCaminho) ? string.Empty : $" ({diag.MkvtoolnixCaminho})"),
            $"  FFmpeg     : {(diag.FfmpegDisponivel ? "DISPONIVEL" : "AUSENTE")}"
                + (string.IsNullOrEmpty(diag.FfmpegCaminho) ? string.Empty : $" ({diag.FfmpegCaminho})"),
            $"  GPU / VRAM : {resumoGpu}",
            $"  Permissoes : execucao={(diag.Permissoes.EscritaExecucao ? "OK" : "NEGADA")}, logs={(diag.Permissoes.EscritaLogs ? "OK" : "NEGADA")}",
            $"  SQLite WAL : {(diag.CacheSqlite.Ok ? "OK" : "FALHA")} (schema v{diag.CacheSqlite.SchemaVersion}, {diag.CacheSqlite.Caminho})",
        };

        if (!string.IsNullOrEmpty(diag.ErrorMessage))
            linhas.Add($"  Erro       : {diag.ErrorMessage}");

        return string.Join(Environment.NewLine, linhas);
    }
}
