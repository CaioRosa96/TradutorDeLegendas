using Tdl.Adapters.Media.Locator;
using Tdl.Adapters.Media.Processes;
using Tdl.Domain.Contracts;

namespace Tdl.Adapters.Media.Dependencies;

/// <summary>
/// Diagnóstico, vinculação de pasta customizada e instalação oficial via winget para MKVToolNix (GPLv2).
/// </summary>
public sealed class InstaladorDependenciasWinget
{
    public const string UrlPaginaOficialMkvToolNix = "https://mkvtoolnix.download/downloads.html#windows";
    public const string WingetIdMkvToolNix = "MoritzBunkus.MKVToolNix";

    private readonly LocalizadorFerramentasMidia _localizador;
    private readonly Action<string, string?> _salvarPastaCustom;

    public InstaladorDependenciasWinget(
        LocalizadorFerramentasMidia localizador,
        Action<string, string?>? salvarPastaCustom = null)
    {
        _localizador = localizador;
        _salvarPastaCustom = salvarPastaCustom ?? ((_, _) => { });
    }

    public StatusDependencias Diagnosticar()
    {
        var mkvOk = _localizador.CheckDependencies();
        var caminhoMkv = mkvOk ? _localizador.ObterPastaMkvToolNix() : string.Empty;
        var caminhoFf = _localizador.ObterCaminhoFfmpeg() ?? string.Empty;
        return new StatusDependencias(mkvOk, caminhoFf.Length > 0, caminhoMkv, caminhoFf);
    }

    public (bool Sucesso, string CaminhoValidado) DefinirPastaExistente(string caminhoPasta)
    {
        var pastaValida = LocalizadorFerramentasMidia.ValidarPastaMkvToolNix(caminhoPasta);
        if (pastaValida is null)
            return (false, string.Empty);

        var ffmpegCandidato = Path.Combine(pastaValida, "ffmpeg.exe");
        _salvarPastaCustom(pastaValida, File.Exists(ffmpegCandidato) ? pastaValida : null);
        return (true, pastaValida);
    }

    public string ObterPastaDestinoLocal() => Path.Combine(_localizador.DiretorioExecucao, "mkvtoolnix");

    public async Task<string> InstalarAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_localizador.CheckDependencies())
            return _localizador.ObterPastaMkvToolNix();

        var winget = LocalizadorFerramentasMidia.LocalizarNoPath("winget.exe")
            ?? LocalizadorFerramentasMidia.LocalizarNoPath("winget");

        if (!string.IsNullOrEmpty(winget))
        {
            string[] args =
            [
                "install",
                "--id", WingetIdMkvToolNix,
                "-e",
                "--accept-source-agreements",
                "--accept-package-agreements",
            ];
            try
            {
                await ExecutorProcessoExterno.ExecutarAsync(winget, args, TimeSpan.FromSeconds(300), ct: ct)
                    .ConfigureAwait(false);
                if (_localizador.CheckDependencies())
                    return _localizador.ObterPastaMkvToolNix();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
            }
        }

        throw new InvalidOperationException(
            "Nao foi possivel instalar o MKVToolNix automaticamente via winget. " +
            $"Baixe manualmente em {UrlPaginaOficialMkvToolNix} ou selecione a pasta existente.");
    }
}
