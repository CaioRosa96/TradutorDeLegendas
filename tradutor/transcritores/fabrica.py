"""Fábrica polimórfica de motores Whisper e adaptador resiliente GPU -> CPU."""
from __future__ import annotations

from collections.abc import Callable

from .base import ITranscritor, ResultadoTranscricao
from .hardware_gpu import DetectorHardwareGPU
from .repositorio_modelos import RepositorioModelosWhisper
from .repositorio_runtime_gpu import RepositorioRuntimeGpu
from .whisper_cpp import ExcecaoErroRuntimeGpu, MotorWhisperCpp
from .whisperfile import MotorWhisperfile


class TranscritorResiliente(ITranscritor):
    """Encapsula um motor GPU primário com fallback automático e transparente para CPU."""

    def __init__(
        self,
        primario: ITranscritor,
        fallback_cpu: ITranscritor,
        log_cb: Callable[[str], None] | None = None,
    ):
        self._primario = primario
        self._fallback_cpu = fallback_cpu
        self._log = log_cb or (lambda _msg: None)

    def esta_disponivel(self) -> bool:
        """Retorna True se o motor primário ou o fallback em CPU estiverem utilizáveis."""
        return self._primario.esta_disponivel() or self._fallback_cpu.esta_disponivel()

    def transcrever(
        self,
        caminho_audio: str,
        idioma: str = "auto",
        cancelado_cb: Callable[[], bool] | None = None,
    ) -> ResultadoTranscricao:
        """Executa o motor GPU e aciona fallback em CPU caso ocorra erro de runtime gráfico/VRAM."""
        try:
            return self._primario.transcrever(caminho_audio, idioma=idioma, cancelado_cb=cancelado_cb)
        except (ExcecaoErroRuntimeGpu, OSError) as exc:
            if cancelado_cb and cancelado_cb():
                raise
            if not self._fallback_cpu.esta_disponivel():
                raise
            self._log(
                f"[AVISO] Falha no backend GPU ({exc}). Acionando fallback automático em CPU (Whisperfile)..."
            )
            return self._fallback_cpu.transcrever(caminho_audio, idioma=idioma, cancelado_cb=cancelado_cb)


class FabricaTranscritores:
    """Seleciona e compõe o motor de transcrição adequado ao hardware e preferências."""

    @staticmethod
    def criar(
        id_modelo: str | None = None,
        aceleracao: str = "auto",
        backend_gpu: str = "auto",
        baixar_runtime_gpu: bool = False,
        log_cb: Callable[[str], None] | None = None,
        detector_gpu: type[DetectorHardwareGPU] = DetectorHardwareGPU,
        repo_runtime: type[RepositorioRuntimeGpu] = RepositorioRuntimeGpu,
        repo_modelos: type[RepositorioModelosWhisper] = RepositorioModelosWhisper,
        motor_cpu_cls: Callable[..., ITranscritor] = MotorWhisperfile,
    ) -> ITranscritor:
        """Instancia MotorWhisperCpp (+ fallback CPU) quando apto ou MotorWhisperfile em CPU."""
        log = log_cb or (lambda _msg: None)
        modo = (aceleracao or "auto").strip().lower()
        modelo = id_modelo or "small"

        if motor_cpu_cls is MotorWhisperfile and repo_modelos is RepositorioModelosWhisper:
            motor_cpu = motor_cpu_cls(id_modelo=modelo)
        elif motor_cpu_cls is MotorWhisperfile:
            motor_cpu = motor_cpu_cls(id_modelo=modelo, repositorio=repo_modelos)
        else:
            # Permite que testes unitários que mockam MotorWhisperfile no módulo chamador interceptem o motor
            return motor_cpu_cls(id_modelo=modelo)

        if modo == "cpu":
            log("[INFO] Aceleração Whisper configurada para CPU (Whisperfile).")
            return motor_cpu

        info_gpu = detector_gpu.detectar()
        cabe, motivo = detector_gpu.cabe_na_vram(modelo, info_gpu)
        if not cabe:
            if info_gpu.disponivel:
                log(
                    f"[INFO] GPU '{info_gpu.nome}' ({info_gpu.vram_livre_mb} MB livres) não comporta offload "
                    f"completo do modelo '{modelo}' ({motivo}). Usando CPU (Whisperfile)."
                )
            else:
                log("[INFO] Nenhuma GPU compatível detectada. Usando CPU (Whisperfile).")
            return motor_cpu

        resolvido = repo_runtime.resolver_executavel_gpu(backend_gpu)
        if resolvido is None and baixar_runtime_gpu and info_gpu.suporta_vulkan:
            try:
                log("[INFO] Baixando runtime GPU Vulkan verificado para aceleração Whisper...")
                repo_runtime.baixar_runtime_gpu("vulkan")
                resolvido = repo_runtime.resolver_executavel_gpu(backend_gpu)
            except Exception as exc:
                log(f"[AVISO] Falha ao baixar runtime GPU Vulkan ({exc}). Seguindo em CPU (Whisperfile).")

        if resolvido is None:
            log("[INFO] Runtime GPU ainda não instalado em bin/. Usando CPU (Whisperfile).")
            return motor_cpu

        exe_gpu, backend_efetivo = resolvido
        if repo_modelos.caminho_peso_ggml(modelo) is None and repo_modelos.caminho_modelo(modelo) is not None:
            try:
                repo_modelos.garantir_arquivo_modelo_ggml(modelo)
            except Exception as exc:
                log(f"[AVISO] Falha ao extrair pesos GGML locais ({exc}). Seguindo em CPU (Whisperfile).")
                return motor_cpu

        motor_gpu = MotorWhisperCpp(
            caminho_executavel=exe_gpu,
            id_modelo=modelo,
            backend=backend_efetivo,
            repo_runtime=repo_runtime,
            repo_modelos=repo_modelos,
        )
        if not motor_gpu.esta_disponivel():
            return motor_cpu

        log(
            f"[INFO] Aceleração GPU ({backend_efetivo.upper()}) ativa em '{info_gpu.nome}' "
            f"({info_gpu.vram_livre_mb} MB livres; modelo '{modelo}')."
        )
        return TranscritorResiliente(motor_gpu, motor_cpu, log_cb=log)
