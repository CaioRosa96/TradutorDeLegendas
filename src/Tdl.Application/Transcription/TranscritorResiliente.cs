using System.ComponentModel;
using Tdl.Domain.Contracts;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Ports;

namespace Tdl.Application.Transcription;

/// <summary>
/// Encapsula um motor Whisper GPU primário com fallback automático e transparente para CPU.
/// </summary>
public sealed class TranscritorResiliente : ITranscritor
{
    private readonly ITranscritor _primario;
    private readonly ITranscritor _fallbackCpu;
    private readonly Action<string> _log;

    public TranscritorResiliente(
        ITranscritor primario,
        ITranscritor fallbackCpu,
        Action<string>? logCallback = null)
    {
        _primario = primario ?? throw new ArgumentNullException(nameof(primario));
        _fallbackCpu = fallbackCpu ?? throw new ArgumentNullException(nameof(fallbackCpu));
        _log = logCallback ?? (_ => { });
    }

    public bool EstaDisponivel() => _primario.EstaDisponivel() || _fallbackCpu.EstaDisponivel();

    public async Task<ResultadoTranscricao> TranscreverAsync(
        string caminhoAudio,
        string idioma = "auto",
        CancellationToken ct = default)
    {
        try
        {
            return await _primario.TranscreverAsync(caminhoAudio, idioma, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ExcecaoErroRuntimeGpu or IOException or Win32Exception)
        {
            if (ct.IsCancellationRequested || !_fallbackCpu.EstaDisponivel())
                throw;

            _log($"[AVISO] Falha no backend GPU ({ex.Message}). Acionando fallback automático em CPU (Whisperfile)...");
            return await _fallbackCpu.TranscreverAsync(caminhoAudio, idioma, ct).ConfigureAwait(false);
        }
    }
}
