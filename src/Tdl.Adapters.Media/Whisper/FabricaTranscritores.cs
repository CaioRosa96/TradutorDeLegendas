using Tdl.Domain.Ports;

namespace Tdl.Adapters.Media.Whisper;

/// <summary>
/// Fábrica polimórfica que instancia Whisper GPU (+ fallback CPU resiliente) ou Whisper CPU.
/// </summary>
public sealed class FabricaTranscritores
{
    private readonly IDetectorHardwareGpuPort _detectorGpu;
    private readonly RepositorioRuntimeGpu _repoRuntime;
    private readonly RepositorioModelosWhisper _repoModelos;
    private readonly string _diretorioExecucao;
    private readonly Func<ITranscritor, ITranscritor, Action<string>?, ITranscritor> _criarResiliente;

    public FabricaTranscritores(
        IDetectorHardwareGpuPort detectorGpu,
        RepositorioRuntimeGpu repoRuntime,
        RepositorioModelosWhisper repoModelos,
        Func<ITranscritor, ITranscritor, Action<string>?, ITranscritor> criarResiliente,
        string? diretorioExecucao = null)
    {
        _detectorGpu = detectorGpu;
        _repoRuntime = repoRuntime;
        _repoModelos = repoModelos;
        _criarResiliente = criarResiliente;
        _diretorioExecucao = diretorioExecucao ?? AppContext.BaseDirectory;
    }

    public ITranscritor Criar(
        string idModelo = "small",
        string aceleracao = "auto",
        string backendGpu = "auto",
        bool baixarRuntimeGpu = false,
        Action<string>? logCb = null)
    {
        var log = logCb ?? (_ => { });
        var modo = (aceleracao ?? "auto").Trim().ToLowerInvariant();
        var modelo = string.IsNullOrWhiteSpace(idModelo) ? "small" : idModelo;
        var motorCpu = new MotorWhisperfile(_repoModelos, modelo, diretorioExecucao: _diretorioExecucao);

        if (modo == "cpu")
        {
            log("[INFO] Aceleração Whisper configurada para CPU (Whisperfile).");
            return motorCpu;
        }

        var infoGpu = _detectorGpu.Detectar();
        var (cabe, motivo) = _detectorGpu.CabeNaVram(modelo, infoGpu);
        if (!cabe)
        {
            if (infoGpu.Disponivel)
                log($"[INFO] GPU '{infoGpu.Nome}' ({infoGpu.VramLivreMb} MB livres) não comporta offload completo do modelo '{modelo}' ({motivo}). Usando CPU (Whisperfile).");
            else
                log("[INFO] Nenhuma GPU compatível detectada. Usando CPU (Whisperfile).");
            return motorCpu;
        }

        var resolvido = _repoRuntime.ResolverExecutavelGpu(backendGpu);
        if (resolvido is null && baixarRuntimeGpu && infoGpu.SuportaVulkan)
        {
            try
            {
                log("[INFO] Baixando runtime GPU Vulkan verificado para aceleração Whisper...");
                _repoRuntime.BaixarRuntimeGpuAsync("vulkan").GetAwaiter().GetResult();
                resolvido = _repoRuntime.ResolverExecutavelGpu(backendGpu);
            }
            catch (Exception ex)
            {
                log($"[AVISO] Falha ao baixar runtime GPU Vulkan ({ex.Message}). Seguindo em CPU (Whisperfile).");
            }
        }

        if (resolvido is null)
        {
            log("[INFO] Runtime GPU ainda não instalado em bin/. Usando CPU (Whisperfile).");
            return motorCpu;
        }

        var (exeGpu, backendEfetivo) = resolvido.Value;
        if (_repoModelos.CaminhoPesoGgml(modelo) is null && _repoModelos.CaminhoModelo(modelo) is not null)
        {
            try
            {
                _repoModelos.GarantirArquivoModeloGgml(modelo);
            }
            catch (Exception ex)
            {
                log($"[AVISO] Falha ao extrair pesos GGML locais ({ex.Message}). Seguindo em CPU (Whisperfile).");
                return motorCpu;
            }
        }

        var motorGpu = new MotorWhisperCpp(_repoRuntime, _repoModelos, modelo, backendEfetivo, caminhoExecutavel: exeGpu);
        if (!motorGpu.EstaDisponivel())
            return motorCpu;

        log($"[INFO] Aceleração GPU ({backendEfetivo.ToUpperInvariant()}) ativa em '{infoGpu.Nome}' ({infoGpu.VramLivreMb} MB livres; modelo '{modelo}').");
        return _criarResiliente(motorGpu, motorCpu, log);
    }
}
