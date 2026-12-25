using System.Diagnostics;
using Tdl.Adapters.Media.Locator;
using Tdl.Adapters.Media.Processes;
using Tdl.Domain.Contracts;
using Tdl.Domain.Localization;
using Tdl.Domain.Ports;

namespace Tdl.Adapters.Media.Whisper;

/// <summary>
/// Motor de transcrição CPU baseado no executável portátil Mozilla Whisperfile.
/// </summary>
public sealed class MotorWhisperfile : ITranscritor
{
    private readonly RepositorioModelosWhisper _repositorio;
    private readonly string _idModelo;
    private readonly string? _caminhoExecutavel;
    private readonly string _diretorioExecucao;
    private readonly TimeSpan _timeout;

    public MotorWhisperfile(
        RepositorioModelosWhisper repositorio,
        string idModelo = "small",
        string? caminhoExecutavel = null,
        string? diretorioExecucao = null,
        TimeSpan? timeout = null)
    {
        _repositorio = repositorio;
        _idModelo = string.IsNullOrWhiteSpace(idModelo) ? "small" : idModelo;
        _caminhoExecutavel = caminhoExecutavel;
        _diretorioExecucao = diretorioExecucao ?? AppContext.BaseDirectory;
        _timeout = timeout ?? TimeSpan.FromSeconds(1800);
    }

    public static string NormalizarIdiomaWhisper(string? idioma)
    {
        var cod = Idiomas.ParaGoogle(idioma);
        return cod == "zh-cn" ? "zh" : cod;
    }

    public string? ResolverExecutavel()
    {
        if (!string.IsNullOrWhiteSpace(_caminhoExecutavel) && File.Exists(_caminhoExecutavel))
            return Path.GetFullPath(_caminhoExecutavel);

        var mod = _repositorio.CaminhoModelo(_idModelo);
        if (mod is not null)
            return mod;

        foreach (var nome in RepositorioModelosWhisper.NomesPadrao)
        {
            foreach (var sub in new[] { "bin", "mkvtoolnix" })
            {
                var cand = Path.Combine(_diretorioExecucao, sub, nome);
                if (File.Exists(cand))
                    return Path.GetFullPath(cand);
            }
        }

        foreach (var nome in RepositorioModelosWhisper.NomesPadrao)
        {
            var noPath = LocalizadorFerramentasMidia.LocalizarNoPath(nome);
            if (noPath is not null)
                return Path.GetFullPath(noPath);
        }

        return null;
    }

    public bool EstaDisponivel() => ResolverExecutavel() is not null;

    public async Task<ResultadoTranscricao> TranscreverAsync(
        string caminhoAudio,
        string idioma = "auto",
        CancellationToken ct = default)
    {
        var exe = ResolverExecutavel() ?? throw new FileNotFoundException("Binário do Mozilla Whisperfile não encontrado.");
        if (!File.Exists(caminhoAudio))
            throw new FileNotFoundException($"Arquivo de áudio não encontrado: {caminhoAudio}");

        var idiomaNorm = NormalizarIdiomaWhisper(idioma);
        if (string.IsNullOrEmpty(idiomaNorm))
            idiomaNorm = "auto";

        var sw = Stopwatch.StartNew();
        var res = await ExecutorProcessoExterno.ExecutarAsync(
            exe, ["-f", caminhoAudio, "-osrt", "-l", idiomaNorm, "-mc", "0"], _timeout, ct: ct)
            .ConfigureAwait(false);
        sw.Stop();

        if (res.ExitCode != 0)
        {
            var detalhe = !string.IsNullOrWhiteSpace(res.StdErr) ? res.StdErr.Trim() : res.StdOut.Trim();
            throw new InvalidOperationException($"Falha na transcrição via Whisperfile (código {res.ExitCode}): {detalhe}");
        }

        var srt = ResolverCaminhoSrt(caminhoAudio);
        return new ResultadoTranscricao(srt, idiomaNorm, Math.Round(sw.Elapsed.TotalSeconds, 2));
    }

    internal static string ResolverCaminhoSrt(string caminhoAudio)
    {
        var primario = $"{caminhoAudio}.srt";
        if (File.Exists(primario))
            return primario;
        var alternativo = Path.ChangeExtension(caminhoAudio, ".srt");
        if (File.Exists(alternativo))
            return alternativo;
        throw new FileNotFoundException("O arquivo .srt não foi gerado após a transcrição.");
    }
}
