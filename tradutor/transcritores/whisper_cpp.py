"""Implementação do motor de transcrição acelerado por GPU via whisper-cli.exe (Vulkan/CUDA)."""
from __future__ import annotations

import os
import subprocess
import tempfile
import time
from collections.abc import Callable

from .base import ITranscritor, ResultadoTranscricao
from .repositorio_modelos import RepositorioModelosWhisper
from .repositorio_runtime_gpu import RepositorioRuntimeGpu
from .whisperfile import MotorWhisperfile


class ExcecaoErroRuntimeGpu(RuntimeError):
    """Sinaliza falha de inicialização gráfica, driver ou alocação de VRAM no runtime GPU."""


class MotorWhisperCpp(ITranscritor):
    """Adaptador para o executável nativo whisper-cli.exe com suporte a Vulkan e CUDA."""

    def __init__(
        self,
        caminho_executavel: str | None = None,
        caminho_modelo_ggml: str | None = None,
        id_modelo: str | None = None,
        backend: str = "auto",
        timeout_segundos: int = 1800,
        repo_runtime: type[RepositorioRuntimeGpu] | None = None,
        repo_modelos: type[RepositorioModelosWhisper] | None = None,
    ):
        self._repo_runtime = repo_runtime or RepositorioRuntimeGpu
        self._repo_modelos = repo_modelos or RepositorioModelosWhisper
        self._backend = backend or "auto"
        self._timeout_segundos = timeout_segundos

        if not id_modelo:
            try:
                from ..config_usuario import PreferenciasUsuario

                id_modelo = PreferenciasUsuario.obter("modelo_whisper", "small")
            except Exception:
                id_modelo = "small"

        self._id_modelo = id_modelo or "small"
        self._caminho_executavel = caminho_executavel
        self._caminho_modelo_ggml = caminho_modelo_ggml

    @property
    def backend_ativo(self) -> str:
        """Retorna o backend GPU resolvido em disco ('vulkan', 'cuda' ou configurado)."""
        if self._caminho_executavel and os.path.isfile(self._caminho_executavel):
            return self._backend
        resolvido = self._repo_runtime.resolver_executavel_gpu(self._backend)
        return resolvido[1] if resolvido else self._backend

    def resolver_executavel(self) -> str | None:
        """Localiza whisper-cli.exe validando as DLLs do backend GPU na mesma pasta."""
        if self._caminho_executavel and os.path.isfile(self._caminho_executavel):
            return os.path.abspath(self._caminho_executavel)
        resolvido = self._repo_runtime.resolver_executavel_gpu(self._backend)
        return resolvido[0] if resolvido else None

    def resolver_peso_ggml(self) -> str | None:
        """Retorna o caminho de ggml-<modelo>.bin se já estiver extraído em disco."""
        if self._caminho_modelo_ggml and os.path.isfile(self._caminho_modelo_ggml):
            return os.path.abspath(self._caminho_modelo_ggml)
        return self._repo_modelos.caminho_peso_ggml(self._id_modelo)

    def esta_disponivel(self) -> bool:
        """Indica se o runtime GPU e o peso (ou .llamafile fonte) estão presentes no disco."""
        if not self.resolver_executavel():
            return False
        if self.resolver_peso_ggml():
            return True
        return self._repo_modelos.caminho_modelo(self._id_modelo) is not None

    def _garantir_peso_pronto(self) -> str:
        """Garante que o arquivo .bin esteja extraído antes de invocar whisper-cli.exe."""
        peso = self.resolver_peso_ggml()
        if peso:
            return peso
        return self._repo_modelos.garantir_arquivo_modelo_ggml(self._id_modelo)

    def transcrever(
        self,
        caminho_audio: str,
        idioma: str = "auto",
        cancelado_cb: Callable[[], bool] | None = None,
    ) -> ResultadoTranscricao:
        """Executa whisper-cli.exe com offload GPU e gera um arquivo .srt sincronizado."""
        exe = self.resolver_executavel()
        if not exe:
            raise ExcecaoErroRuntimeGpu("Executável GPU whisper-cli.exe não encontrado.")

        if not os.path.isfile(caminho_audio):
            raise FileNotFoundError(f"Arquivo de áudio não encontrado: {caminho_audio}")

        try:
            caminho_bin = self._garantir_peso_pronto()
        except Exception as exc:
            raise ExcecaoErroRuntimeGpu(f"Falha ao preparar pesos GGML para GPU: {exc}") from exc

        idioma_norm = MotorWhisperfile._normalizar_idioma_whisper(idioma) or "auto"
        exe_abs = os.path.abspath(exe)
        bin_abs = os.path.abspath(caminho_bin)
        audio_abs = os.path.abspath(caminho_audio)
        comando = [exe_abs, "-m", bin_abs, "-f", audio_abs, "-osrt", "-l", idioma_norm, "-mc", "0"]
        pasta_exe = os.path.dirname(exe_abs)
        flags = subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0

        inicio = time.time()
        if cancelado_cb is not None:
            with tempfile.TemporaryFile(mode="w+t", encoding="utf-8", errors="ignore") as out_f, \
                 tempfile.TemporaryFile(mode="w+t", encoding="utf-8", errors="ignore") as err_f:
                proc = subprocess.Popen(
                    comando,
                    stdout=out_f,
                    stderr=err_f,
                    cwd=pasta_exe,
                    creationflags=flags,
                )
                try:
                    while proc.poll() is None:
                        if cancelado_cb():
                            raise RuntimeError("Transcrição via Whisper GPU cancelada pelo usuário.")

                        if (time.time() - inicio) > self._timeout_segundos:
                            raise subprocess.TimeoutExpired(comando, self._timeout_segundos)

                        time.sleep(0.1)

                    retcode = proc.returncode
                    out_f.seek(0)
                    stdout = out_f.read()
                    err_f.seek(0)
                    stderr = err_f.read()
                except Exception:
                    MotorWhisperfile._encerrar_processo(proc)
                    raise
        else:
            resultado_run = subprocess.run(
                comando,
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="ignore",
                check=False,
                cwd=pasta_exe,
                creationflags=flags,
                timeout=self._timeout_segundos,
            )
            retcode = resultado_run.returncode
            stdout, stderr = resultado_run.stdout, resultado_run.stderr

        duracao = round(time.time() - inicio, 2)
        if retcode != 0:
            detalhe = (stderr or stdout or "").strip()
            raise ExcecaoErroRuntimeGpu(f"Falha na transcrição via Whisper GPU (código {retcode}): {detalhe}")

        caminho_srt = f"{audio_abs}.srt"
        if not os.path.exists(caminho_srt):
            alternativo = f"{os.path.splitext(audio_abs)[0]}.srt"
            if os.path.exists(alternativo):
                caminho_srt = alternativo
            else:
                raise ExcecaoErroRuntimeGpu("O arquivo .srt não foi gerado pelo whisper-cli após a execução em GPU.")

        return ResultadoTranscricao(
            caminho_srt=caminho_srt,
            idioma_detectado=idioma_norm,
            duracao_segundos=duracao,
        )
