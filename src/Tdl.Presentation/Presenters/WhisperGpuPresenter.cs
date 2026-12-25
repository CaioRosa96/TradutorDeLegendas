using Tdl.Domain.Contracts;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Whisper;

namespace Tdl.Presentation.Presenters;

/// <summary>
/// Estado visual determinístico calculado para a seção de aceleração GPU do Whisper.
/// </summary>
public sealed record EstadoUiGpuWhisper(
    string ChaveStatus,
    object[] ArgsStatus,
    string TokenCor,
    bool ExibirBotaoRuntime,
    bool ProntoParaGpu);

/// <summary>
/// Presenter puro (Zero-GUI) para decisão de offload GPU e formatação de erros de runtime.
/// </summary>
public static class WhisperGpuPresenter
{
    public static EstadoUiGpuWhisper Avaliar(
        string? modeloId,
        string? modoAceleracao,
        InfoGpu infoGpu,
        bool runtimeInstalado)
    {
        var modo = (modoAceleracao ?? "auto").Trim().ToLowerInvariant();
        var modelo = (modeloId ?? "small").Trim().ToLowerInvariant();

        if (modo == "cpu")
        {
            return new EstadoUiGpuWhisper(
                ChaveStatus: "lbl_gpu_status_cpu_forcado",
                ArgsStatus: [],
                TokenCor: "texto_secundario",
                ExibirBotaoRuntime: false,
                ProntoParaGpu: false);
        }

        if (!infoGpu.Disponivel)
        {
            return new EstadoUiGpuWhisper(
                ChaveStatus: "lbl_gpu_status_ausente",
                ArgsStatus: [],
                TokenCor: "texto_secundario",
                ExibirBotaoRuntime: false,
                ProntoParaGpu: false);
        }

        var (cabe, motivo) = ArvoreRecomendacaoWhisper.CabeNaVram(modelo, infoGpu);
        if (!cabe)
        {
            if (motivo == "diag_gpu_sem_backend")
            {
                return new EstadoUiGpuWhisper(
                    ChaveStatus: "lbl_gpu_status_ausente",
                    ArgsStatus: [],
                    TokenCor: "texto_secundario",
                    ExibirBotaoRuntime: false,
                    ProntoParaGpu: false);
            }

            var custoMb = ArvoreRecomendacaoWhisper.ObterOrcamentoVramMb(modelo);
            return new EstadoUiGpuWhisper(
                ChaveStatus: "lbl_gpu_status_vram_insuf",
                ArgsStatus: [infoGpu.Nome, infoGpu.VramLivreMb, modelo.ToUpperInvariant(), custoMb],
                TokenCor: "destaque_vermelho",
                ExibirBotaoRuntime: false,
                ProntoParaGpu: false);
        }

        if (runtimeInstalado)
        {
            return new EstadoUiGpuWhisper(
                ChaveStatus: "lbl_gpu_status_pronto",
                ArgsStatus: [infoGpu.Nome, infoGpu.VramLivreMb],
                TokenCor: "destaque_verde",
                ExibirBotaoRuntime: false,
                ProntoParaGpu: true);
        }

        return new EstadoUiGpuWhisper(
            ChaveStatus: "lbl_gpu_status_falta_runtime",
            ArgsStatus: [infoGpu.Nome, infoGpu.VramLivreMb],
            TokenCor: "destaque_azul",
            ExibirBotaoRuntime: infoGpu.SuportaVulkan,
            ProntoParaGpu: false);
    }

    public static string TruncarMensagem(string? texto, int limite = 110)
    {
        var partes = (texto ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var limpo = string.Join(' ', partes);
        if (limpo.Length <= limite)
            return limpo;
        if (limite <= 3)
            return limpo[..Math.Max(0, limite)];

        var corte = limpo[..(limite - 3)];
        var ultimoEspaco = corte.LastIndexOf(' ');
        if (ultimoEspaco > 0)
        {
            var prefixo = corte[..ultimoEspaco].TrimEnd(' ', ',', ';', ':', '-');
            if (prefixo.Length > 0)
                return $"{prefixo}...";
        }

        return $"{corte}...";
    }

    public static (string ChaveI18n, object[] Args) ResolverErroDownload(Exception exc, int limite = 110) =>
        exc is ExcecaoRuntimeGpuNaoPublicado
            ? ("lbl_runtime_gpu_nao_publicado", [])
            : ("lbl_runtime_gpu_erro", [TruncarMensagem(exc.Message, limite)]);
}
