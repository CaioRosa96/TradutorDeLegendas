using System.Diagnostics;
using Tdl.Adapters.Media.Processes;
using Tdl.Domain.Contracts;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Ports;

namespace Tdl.Adapters.Media.Whisper;

/// <summary>
/// Motor de transcrição acelerado por GPU via whisper-cli.exe (Vulkan/CUDA).
/// </summary>
public sealed class MotorWhisperCpp : ITranscritor
{
    private readonly RepositorioRuntimeGpu _repoRuntime;
    private readonly RepositorioModelosWhisper _repoModelos;
    private readonly string _idModelo;
    private readonly string _backend;
    private readonly string? _caminhoExecutavel;
    private readonly string? _caminhoModeloGgml;
    private readonly TimeSpan _timeout;

    public MotorWhisperCpp(
        RepositorioRuntimeGpu repoRuntime,
        RepositorioModelosWhisper repoModelos,
        string idModelo = "small",
        string backend = "auto",
        string? caminhoExecutavel = null,
        string? caminhoModeloGgml = null,
        TimeSpan? timeout = null)
    {
        _repoRuntime = repoRuntime;
        _repoModelos = repoModelos;
        _idModelo = string.IsNullOrWhiteSpace(idModelo) ? "small" : idModelo;
        _backend = string.IsNullOrWhiteSpace(backend) ? "auto" : backend;
        _caminhoExecutavel = caminhoExecutavel;
        _caminhoModeloGgml = caminhoModeloGgml;
        _timeout = timeout ?? TimeSpan.FromSeconds(1800);
    }

    public string? ResolverExecutavel()
    {
        if (!string.IsNullOrWhiteSpace(_caminhoExecutavel) && File.Exists(_caminhoExecutavel))
            return Path.GetFullPath(_caminhoExecutavel);
        return _repoRuntime.ResolverExecutavelGpu(_backend)?.Executavel;
    }

    public string? ResolverPesoGgml()
    {
        if (!string.IsNullOrWhiteSpace(_caminhoModeloGgml) && File.Exists(_caminhoModeloGgml))
            return Path.GetFullPath(_caminhoModeloGgml);
        return _repoModelos.CaminhoPesoGgml(_idModelo);
    }

    public bool EstaDisponivel()
    {
        if (ResolverExecutavel() is null)
            return false;
        return ResolverPesoGgml() is not null || _repoModelos.CaminhoModelo(_idModelo) is not null;
    }

    public async Task<ResultadoTranscricao> TranscreverAsync(
        string caminhoAudio,
        string idioma = "auto",
        CancellationToken ct = default)
    {
        var exe = ResolverExecutavel()
            ?? throw new ExcecaoErroRuntimeGpu("Executável GPU whisper-cli.exe não encontrado.");

        if (!File.Exists(caminhoAudio))
            throw new FileNotFoundException($"Arquivo de áudio não encontrado: {caminhoAudio}");

        string caminhoBin;
        try
        {
            caminhoBin = ResolverPesoGgml() ?? _repoModelos.GarantirArquivoModeloGgml(_idModelo, ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ExcecaoErroRuntimeGpu($"Falha ao preparar pesos GGML para GPU: {ex.Message}", ex);
        }

        var idiomaNorm = MotorWhisperfile.NormalizarIdiomaWhisper(idioma);
        if (string.IsNullOrEmpty(idiomaNorm))
            idiomaNorm = "auto";

        var exeAbs = Path.GetFullPath(exe);
        var binAbs = Path.GetFullPath(caminhoBin);
        var audioAbs = Path.GetFullPath(caminhoAudio);

        var sw = Stopwatch.StartNew();
        var res = await ExecutorProcessoExterno.ExecutarAsync(
            exeAbs,
            ["-m", binAbs, "-f", audioAbs, "-osrt", "-l", idiomaNorm, "-mc", "0"],
            _timeout,
            workingDirectory: Path.GetDirectoryName(exeAbs),
            ct: ct).ConfigureAwait(false);
        sw.Stop();

        if (res.ExitCode != 0)
        {
            var detalhe = !string.IsNullOrWhiteSpace(res.StdErr) ? res.StdErr.Trim() : res.StdOut.Trim();
            throw new ExcecaoErroRuntimeGpu($"Falha na transcrição via Whisper GPU (código {res.ExitCode}): {detalhe}");
        }

        try
        {
            var srt = MotorWhisperfile.ResolverCaminhoSrt(audioAbs);
            return new ResultadoTranscricao(srt, idiomaNorm, Math.Round(sw.Elapsed.TotalSeconds, 2));
        }
        catch (FileNotFoundException ex)
        {
            throw new ExcecaoErroRuntimeGpu("O arquivo .srt não foi gerado pelo whisper-cli após a execução em GPU.", ex);
        }
    }
}
