using System.Diagnostics;
using System.Text;

namespace Tdl.Adapters.Media.Processes;

/// <summary>
/// Resultado imutável de execução de um subprocesso externo.
/// </summary>
public sealed record ResultadoProcesso(int ExitCode, string StdOut, string StdErr);

/// <summary>
/// Executor seguro de subprocessos com CreateNoWindow, leitura assíncrona anti-deadlock (>64 KB)
/// e isolamento por Windows Job Object.
/// </summary>
public static class ExecutorProcessoExterno
{
    public static ResultadoProcesso Executar(
        string executavel,
        IReadOnlyList<string> argumentos,
        TimeSpan? timeout = null,
        string? workingDirectory = null,
        CancellationToken ct = default) =>
        ExecutarAsync(executavel, argumentos, timeout, workingDirectory, ct).GetAwaiter().GetResult();

    public static async Task<ResultadoProcesso> ExecutarAsync(
        string executavel,
        IReadOnlyList<string> argumentos,
        TimeSpan? timeout = null,
        string? workingDirectory = null,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executavel,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        if (!string.IsNullOrWhiteSpace(workingDirectory))
            psi.WorkingDirectory = workingDirectory;

        foreach (var arg in argumentos)
            psi.ArgumentList.Add(arg);

        using var job = new WindowsJobObjectGuard();
        using var proc = new Process { StartInfo = psi };

        if (!proc.Start())
            throw new InvalidOperationException($"Não foi possível iniciar o processo: {executavel}");

        job.AssociarProcesso(proc);

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = proc.StandardError.ReadToEndAsync(CancellationToken.None);

        using var timeoutCts = timeout.HasValue ? new CancellationTokenSource(timeout.Value) : null;
        using var linkedCts = timeoutCts is not null
            ? CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token)
            : CancellationTokenSource.CreateLinkedTokenSource(ct);

        try
        {
            await proc.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            EncerrarArvoreProcesso(proc);
            if (timeoutCts is not null && timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
                throw new TimeoutException($"Tempo limite excedido ao executar '{Path.GetFileName(executavel)}'.");
            throw;
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return new ResultadoProcesso(proc.ExitCode, stdout, stderr);
    }

    public static void EncerrarArvoreProcesso(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
        }
    }
}
