using System.Diagnostics;

namespace Tdl.Adapters.Media.Locator;

/// <summary>
/// Localizador determinístico de MKVToolNix e FFmpeg (custom -> local -> sistema -> PATH)
/// e abertura segura de pastas no explorador do sistema operacional.
/// </summary>
public sealed class LocalizadorFerramentasMidia
{
    public const string SystemMkvToolNix = @"C:\Program Files\MKVToolNix";
    public const string SystemMkvToolNixX86 = @"C:\Program Files (x86)\MKVToolNix";

    private readonly string _diretorioExecucao;
    private readonly Func<string?> _obterMkvCustom;
    private readonly Func<string?> _obterFfmpegCustom;

    public LocalizadorFerramentasMidia(
        string? diretorioExecucao = null,
        Func<string?>? obterMkvCustom = null,
        Func<string?>? obterFfmpegCustom = null)
    {
        _diretorioExecucao = diretorioExecucao ?? AppContext.BaseDirectory;
        _obterMkvCustom = obterMkvCustom ?? (() => null);
        _obterFfmpegCustom = obterFfmpegCustom ?? (() => null);
    }

    public string DiretorioExecucao => _diretorioExecucao;

    public static string? ValidarPastaMkvToolNix(string? caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho))
            return null;

        var limpo = Path.GetFullPath(caminho.Trim());
        if (File.Exists(limpo))
            limpo = Path.GetDirectoryName(limpo) ?? limpo;

        string[] candidatas =
        [
            limpo,
            Path.Combine(limpo, "bin"),
            Path.Combine(limpo, "mkvtoolnix"),
        ];

        foreach (var pasta in candidatas)
        {
            if (File.Exists(Path.Combine(pasta, "mkvmerge.exe"))
                && File.Exists(Path.Combine(pasta, "mkvextract.exe")))
            {
                return pasta;
            }
        }

        return null;
    }

    public string ObterPastaMkvToolNix()
    {
        var custom = ValidarPastaMkvToolNix(_obterMkvCustom());
        if (custom is not null)
            return custom;

        foreach (var sub in new[] { "mkvtoolnix", "bin" })
        {
            var local = ValidarPastaMkvToolNix(Path.Combine(_diretorioExecucao, sub));
            if (local is not null)
                return local;
        }

        foreach (var pastaSis in new[] { SystemMkvToolNix, SystemMkvToolNixX86 })
        {
            var sis = ValidarPastaMkvToolNix(pastaSis);
            if (sis is not null)
                return sis;
        }

        var noPath = LocalizarNoPath("mkvmerge.exe") ?? LocalizarNoPath("mkvmerge");
        if (noPath is not null)
        {
            var pastaPath = ValidarPastaMkvToolNix(Path.GetDirectoryName(noPath));
            if (pastaPath is not null)
                return pastaPath;
        }

        return SystemMkvToolNix;
    }

    public (string MkvMerge, string MkvExtract) ObterBinariosMkv()
    {
        var pasta = ObterPastaMkvToolNix();
        return (Path.Combine(pasta, "mkvmerge.exe"), Path.Combine(pasta, "mkvextract.exe"));
    }

    public bool CheckDependencies()
    {
        var (mkvMerge, mkvExtract) = ObterBinariosMkv();
        return File.Exists(mkvMerge) && File.Exists(mkvExtract);
    }

    public string? ObterCaminhoFfmpeg()
    {
        string?[] customs = [_obterFfmpegCustom(), _obterMkvCustom()];
        foreach (var raw in customs)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            var custom = raw.Trim();
            if (File.Exists(custom) && string.Equals(Path.GetFileName(custom), "ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                return Path.GetFullPath(custom);

            foreach (var sub in new[] { "", "bin", "mkvtoolnix" })
            {
                var cand = string.IsNullOrEmpty(sub)
                    ? Path.Combine(custom, "ffmpeg.exe")
                    : Path.Combine(custom, sub, "ffmpeg.exe");
                if (File.Exists(cand))
                    return Path.GetFullPath(cand);
            }
        }

        foreach (var sub in new[] { "bin", "mkvtoolnix" })
        {
            var cand = Path.Combine(_diretorioExecucao, sub, "ffmpeg.exe");
            if (File.Exists(cand))
                return Path.GetFullPath(cand);
        }

        foreach (var padrao in new[] { @"C:\Program Files\ffmpeg\bin\ffmpeg.exe", @"C:\ffmpeg\bin\ffmpeg.exe" })
        {
            if (File.Exists(padrao))
                return padrao;
        }

        var noPath = LocalizarNoPath("ffmpeg.exe") ?? LocalizarNoPath("ffmpeg");
        return noPath is not null ? Path.GetFullPath(noPath) : null;
    }

    public static string? LocalizarNoPath(string executavel)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
            return null;

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidato = Path.Combine(dir, executavel);
                if (File.Exists(candidato))
                    return candidato;
            }
            catch (ArgumentException)
            {
            }
        }

        return null;
    }

    public static bool AbrirPastaNoSistema(string caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho) || !Directory.Exists(caminho))
            return false;

        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{caminho}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                return true;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = OperatingSystem.IsMacOS() ? "open" : "xdg-open",
                ArgumentList = { caminho },
                UseShellExecute = false,
            });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
