using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;

namespace Tdl.Desktop;

public static partial class Program
{
    private const int AttachParentProcess = -1;

    private static readonly HashSet<string> FlagsCli = new(StringComparer.OrdinalIgnoreCase)
    {
        "--headless",
        "--check",
        "--feed-glossary",
        "-h",
        "--help",
        "-i",
        "--input",
    };

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int dwProcessId);

    [STAThread]
    public static int Main(string[] args)
    {
        if (DeveDelegarParaCli(args))
            return ExecutarCliExterno(args);

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    public static bool DeveDelegarParaCli(string[] args) =>
        args.Length > 0 && args.Any(a => FlagsCli.Contains(a));

    private static int ExecutarCliExterno(string[] args)
    {
        if (OperatingSystem.IsWindows() && !Console.IsOutputRedirected && !Console.IsErrorRedirected)
            AttachConsole(AttachParentProcess);

        var cliPath = LocalizarExecutavelCli();
        if (cliPath is null)
        {
            Console.Error.WriteLine("ERRO: TradutorLegendas.Cli.exe nao encontrado no diretorio da aplicacao.");
            return 4;
        }

        var encaminharStdin = Console.IsInputRedirected
            && args.Any(a => string.Equals(a, "--feed-glossary", StringComparison.OrdinalIgnoreCase));

        var psi = new ProcessStartInfo(cliPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = encaminharStdin,
            WorkingDirectory = Environment.CurrentDirectory,
        };

        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var processo = new Process { StartInfo = psi };
        processo.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
                Console.Out.WriteLine(e.Data);
        };
        processo.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
                Console.Error.WriteLine(e.Data);
        };

        processo.Start();
        processo.BeginOutputReadLine();
        processo.BeginErrorReadLine();

        if (encaminharStdin)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var entrada = await Console.In.ReadToEndAsync().ConfigureAwait(false);
                    await processo.StandardInput.WriteAsync(entrada).ConfigureAwait(false);
                    processo.StandardInput.Close();
                }
                catch (Exception)
                {
                }
            });
        }

        processo.WaitForExit();
        Console.Out.Flush();
        Console.Error.Flush();
        return processo.ExitCode;
    }

    private static string? LocalizarExecutavelCli()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidatos = new[]
        {
            Path.Combine(baseDir, "TradutorLegendas.Cli.exe"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "Tdl.Cli", "bin", "Release", "net9.0", "TradutorLegendas.Cli.exe")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "Tdl.Cli", "bin", "Debug", "net9.0", "TradutorLegendas.Cli.exe")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "Tdl.Cli", "bin", "Release", "net9.0", "win-x64", "publish", "TradutorLegendas.Cli.exe")),
        };

        return candidatos.FirstOrDefault(File.Exists);
    }
}
