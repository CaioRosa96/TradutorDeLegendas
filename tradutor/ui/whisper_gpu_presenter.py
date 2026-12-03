"""Presenter puro (sem dependências gráficas) para estado de aceleração GPU do Whisper."""
from __future__ import annotations

from dataclasses import dataclass

from ..transcritores.hardware_gpu import DetectorHardwareGPU, InfoGPU
from ..transcritores.repositorio_runtime_gpu import ExcecaoRuntimeGpuNaoPublicado


@dataclass(frozen=True, slots=True)
class EstadoUiGpuWhisper:
    """Representa o estado visual calculado para a seção de GPU no seletor Whisper."""

    chave_status: str
    args_status: tuple[object, ...]
    token_cor: str
    exibir_botao_runtime: bool
    pronto_para_gpu: bool


class WhisperGpuPresenter:
    """Calcula rótulos, cores e ações disponíveis para offload GPU sem depender de Tkinter."""

    @staticmethod
    def avaliar(
        modelo_id: str,
        modo_aceleracao: str,
        info_gpu: InfoGPU,
        runtime_instalado: bool,
    ) -> EstadoUiGpuWhisper:
        """Determina o estado determinístico exibido no painel de aceleração GPU."""
        modo = (modo_aceleracao or "auto").strip().lower()
        modelo = (modelo_id or "small").strip().lower()

        if modo == "cpu":
            return EstadoUiGpuWhisper(
                chave_status="lbl_gpu_status_cpu_forcado",
                args_status=(),
                token_cor="texto_secundario",
                exibir_botao_runtime=False,
                pronto_para_gpu=False,
            )

        if not info_gpu.disponivel:
            return EstadoUiGpuWhisper(
                chave_status="lbl_gpu_status_ausente",
                args_status=(),
                token_cor="texto_secundario",
                exibir_botao_runtime=False,
                pronto_para_gpu=False,
            )

        cabe, motivo = DetectorHardwareGPU.cabe_na_vram(modelo, info_gpu)
        if not cabe:
            if motivo == "diag_gpu_sem_backend":
                return EstadoUiGpuWhisper(
                    chave_status="lbl_gpu_status_ausente",
                    args_status=(),
                    token_cor="texto_secundario",
                    exibir_botao_runtime=False,
                    pronto_para_gpu=False,
                )
            custo_mb = DetectorHardwareGPU.ORCAMENTO_VRAM_MB.get(modelo, 2100)
            return EstadoUiGpuWhisper(
                chave_status="lbl_gpu_status_vram_insuf",
                args_status=(info_gpu.nome, info_gpu.vram_livre_mb, modelo.upper(), custo_mb),
                token_cor="destaque_vermelho",
                exibir_botao_runtime=False,
                pronto_para_gpu=False,
            )

        if runtime_instalado:
            return EstadoUiGpuWhisper(
                chave_status="lbl_gpu_status_pronto",
                args_status=(info_gpu.nome, info_gpu.vram_livre_mb),
                token_cor="destaque_verde",
                exibir_botao_runtime=False,
                pronto_para_gpu=True,
            )

        return EstadoUiGpuWhisper(
            chave_status="lbl_gpu_status_falta_runtime",
            args_status=(info_gpu.nome, info_gpu.vram_livre_mb),
            token_cor="destaque_azul",
            exibir_botao_runtime=bool(info_gpu.suporta_vulkan),
            pronto_para_gpu=False,
        )

    @staticmethod
    def truncar_mensagem(texto: str, limite: int = 110) -> str:
        """Compacta mensagens longas respeitando fronteiras de palavra para exibição na UI."""
        limpo = " ".join((texto or "").split())
        if len(limpo) <= limite:
            return limpo
        if limite <= 3:
            return limpo[:limite]
        corte = limpo[: limite - 3]
        if " " in corte:
            prefixo = corte.rsplit(" ", 1)[0].rstrip(" ,;:-")
            if prefixo:
                return f"{prefixo}..."
        return f"{corte}..."

    @classmethod
    def resolver_erro_download(
        cls,
        exc: BaseException,
        limite: int = 110,
    ) -> tuple[str, tuple[object, ...]]:
        """Mapeia exceções de download do runtime GPU para chaves i18n amigáveis."""
        if isinstance(exc, ExcecaoRuntimeGpuNaoPublicado):
            return "lbl_runtime_gpu_nao_publicado", ()
        return "lbl_runtime_gpu_erro", (cls.truncar_mensagem(str(exc), limite),)
