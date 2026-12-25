using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Tdl.Domain.Versioning;

namespace Tdl.Presentation.Logging;

/// <summary>
/// Sistema de logging lazy e resiliente: retenção de 7 dias, teto diário de 20 MB,
/// fallback de diretório por arquivo-sonda, sanitização de segredos e hooks globais de crash.
/// </summary>
public sealed partial class LoggerRotativo
{
    public const int DiasRetencaoPadrao = 7;
    public const long LimiteBytesArquivoPadrao = 20L * 1024L * 1024L;

    private readonly object _lock = new();
    private readonly long _limiteBytes;
    private readonly int _diasRetencao;
    private readonly Func<string, string> _sanitizar;

    private bool _inicializado;
    private bool _bloqueadoPorTeto;
    private string? _caminhoArquivo;
    private bool _hooksInstalados;

    public LoggerRotativo(
        long limiteBytes = LimiteBytesArquivoPadrao,
        int diasRetencao = DiasRetencaoPadrao,
        Func<string, string>? sanitizar = null)
    {
        _limiteBytes = limiteBytes;
        _diasRetencao = Math.Max(1, diasRetencao);
        _sanitizar = sanitizar ?? SanitizarPadrao;
    }

    public static string EscolherDiretorioLogs(string? diretorioPreferido = null, string? diretorioExecucao = null)
    {
        var candidatos = new List<string>();
        var envDir = Environment.GetEnvironmentVariable("TRADUTOR_LOG_DIR");

        if (!string.IsNullOrWhiteSpace(diretorioPreferido))
            candidatos.Add(diretorioPreferido);
        else if (!string.IsNullOrWhiteSpace(envDir))
            candidatos.Add(envDir);
        else
            candidatos.Add(Path.Combine(diretorioExecucao ?? AppContext.BaseDirectory, "logs"));

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        candidatos.Add(Path.Combine(localAppData, "TradutorLegendas26", "logs"));
        candidatos.Add(Path.Combine(Path.GetTempPath(), "TradutorLegendas26", "logs"));

        foreach (var pasta in candidatos)
        {
            try
            {
                Directory.CreateDirectory(pasta);
                var sonda = Path.Combine(pasta, $".sonda_escrita_{Environment.ProcessId}_{Environment.CurrentManagedThreadId}");
                File.WriteAllText(sonda, "ok");
                File.Delete(sonda);
                return pasta;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return candidatos[^1];
    }

    public static int ExpurgarLogsAntigos(string logDir, int diasRetencao = DiasRetencaoPadrao, DateTime? referencia = null)
    {
        if (!Directory.Exists(logDir))
            return 0;

        var refDate = (referencia ?? DateTime.Now).Date;
        var dataLimite = refDate.AddDays(-(Math.Max(1, diasRetencao) - 1));
        var removidos = 0;

        try
        {
            foreach (var caminho in Directory.EnumerateFiles(logDir, "tradutor_*.log"))
            {
                var nome = Path.GetFileName(caminho);
                var m = PadraoArquivoLog().Match(nome);
                if (!m.Success)
                    continue;
                if (!DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dataArq))
                    continue;

                if (dataArq.Date < dataLimite)
                {
                    try
                    {
                        File.Delete(caminho);
                        removidos++;
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        }
        catch (IOException)
        {
        }

        return removidos;
    }

    public static string DetectarSistemaOperacional()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var chave = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                if (chave is not null)
                {
                    var buildStr = chave.GetValue("CurrentBuildNumber")?.ToString();
                    if (int.TryParse(buildStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var buildNum))
                    {
                        var nomeWin = buildNum >= 22000 ? "Windows 11" : "Windows 10";
                        var displayVer = chave.GetValue("DisplayVersion")?.ToString() ?? string.Empty;
                        var ubr = chave.GetValue("UBR")?.ToString();
                        var sufixoBuild = string.IsNullOrEmpty(ubr) ? buildNum.ToString(CultureInfo.InvariantCulture) : $"{buildNum}.{ubr}";
                        return string.IsNullOrEmpty(displayVer)
                            ? $"{nomeWin} (build {sufixoBuild})"
                            : $"{nomeWin} {displayVer} (build {sufixoBuild})";
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        return RuntimeInformation.OSDescription;
    }

    public void Inicializar(string? diretorioPreferido = null, bool instalarHooks = true)
    {
        lock (_lock)
        {
            if (_inicializado)
                return;

            var logDir = EscolherDiretorioLogs(diretorioPreferido);
            ExpurgarLogsAntigos(logDir, _diasRetencao);
            _caminhoArquivo = Path.Combine(logDir, $"tradutor_{DateTime.Now:yyyyMMdd}.log");
            _inicializado = true;

            EscreverLinhaSemLock("INFO", $"===== Tradutor de Legendas v{InfoVersao.Numero} | {DetectarSistemaOperacional()} | .NET {Environment.Version} =====");

            if (instalarHooks && !_hooksInstalados)
            {
                AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                {
                    if (args.ExceptionObject is Exception ex)
                        Critical($"Excecao fatal nao tratada na thread principal: {ex}");
                };
                TaskScheduler.UnobservedTaskException += (_, args) =>
                {
                    Critical($"Excecao nao observada em Task: {args.Exception}");
                };
                _hooksInstalados = true;
            }
        }
    }

    public void Info(string mensagem) => Log("INFO", mensagem);
    public void Warning(string mensagem) => Log("WARNING", mensagem);
    public void Error(string mensagem) => Log("ERROR", mensagem);
    public void Critical(string mensagem) => Log("CRITICAL", mensagem);

    public void Log(string nivel, string mensagem)
    {
        lock (_lock)
        {
            if (!_inicializado)
                Inicializar();
            EscreverLinhaSemLock(nivel, mensagem);
        }
    }

    private void EscreverLinhaSemLock(string nivel, string mensagem)
    {
        if (_bloqueadoPorTeto || string.IsNullOrEmpty(_caminhoArquivo))
            return;

        try
        {
            var info = new FileInfo(_caminhoArquivo);
            if (info.Exists && info.Length >= _limiteBytes)
            {
                var aviso = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [WARNING] - Tradutor - Limite diario de log atingido ({_limiteBytes} bytes); novas entradas serao suprimidas neste arquivo.{Environment.NewLine}";
                File.AppendAllText(_caminhoArquivo, aviso, new UTF8Encoding(false));
                _bloqueadoPorTeto = true;
                return;
            }

            var sanitizada = _sanitizar(mensagem ?? string.Empty);
            var linha = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [{nivel}] - Tradutor - {sanitizada}{Environment.NewLine}";
            File.AppendAllText(_caminhoArquivo, linha, new UTF8Encoding(false));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string SanitizarPadrao(string texto)
    {
        var r = PadraoBearer().Replace(texto, "$1[REDACTED]");
        r = PadraoDeepL().Replace(r, "$1[REDACTED]");
        r = PadraoGoogleKey().Replace(r, "$1[REDACTED]");
        return PadraoQueryKey().Replace(r, "$1[REDACTED]");
    }

    [GeneratedRegex(@"^tradutor_(\d{8})\.log$", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoArquivoLog();

    [GeneratedRegex(@"(Bearer\s+)[^\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoBearer();

    [GeneratedRegex(@"(DeepL-Auth-Key\s+)[^\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoDeepL();

    [GeneratedRegex(@"(x-goog-api-key:\s*)[^\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoGoogleKey();

    [GeneratedRegex(@"([?&]key=)[^&\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoQueryKey();
}
