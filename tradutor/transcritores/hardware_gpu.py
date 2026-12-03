"""Detecção de hardware GPU, driver Vulkan/CUDA e orçamento determinístico de VRAM."""
from __future__ import annotations

import ctypes
import os
import shutil
import subprocess
from dataclasses import dataclass
from typing import Final


@dataclass(frozen=True, slots=True)
class InfoGPU:
    """Value Object imutável com as capacidades e memória de vídeo da GPU detectada."""

    disponivel: bool
    fabricante: str
    nome: str
    vram_total_mb: int
    vram_livre_mb: int
    vram_estimada: bool = False
    suporta_vulkan: bool = False
    suporta_cuda: bool = False
    compute_cap: str = ""


class DetectorHardwareGPU:
    """Inspeciona GPUs NVIDIA, AMD e Intel e valida offload completo por modelo Whisper."""

    ORCAMENTO_VRAM_MB: Final[dict[str, int]] = {
        "tiny": 380,
        "small": 900,
        "medium": 2100,
        "large-v3": 3800,
    }
    ADAPTADORES_IGNORADOS: Final[tuple[str, ...]] = (
        "microsoft basic render",
        "parsec",
        "rdpudd",
        "citrix",
        "vmware",
        "virtualbox",
        "hyper-v",
    )
    _CHAVE_VIDEO_WIN: Final[str] = r"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"

    @staticmethod
    def verificar_driver_vulkan() -> bool:
        """Verifica de forma rápida se a biblioteca de runtime Vulkan está instalada no sistema."""
        if os.name == "nt":
            try:
                ctypes.WinDLL("vulkan-1.dll")
                return True
            except OSError:
                return False
        return shutil.which("vulkaninfo") is not None

    @staticmethod
    def _inferir_fabricante(nome: str) -> str:
        """Identifica o fabricante da GPU a partir do nome comercial do adaptador."""
        texto = (nome or "").lower()
        if "nvidia" in texto or "geforce" in texto or "quadro" in texto or "rtx" in texto or "gtx" in texto:
            return "nvidia"
        if "amd" in texto or "radeon" in texto or "rx " in texto:
            return "amd"
        if "intel" in texto or "arc" in texto or "iris" in texto or "uhd" in texto or "hd graphics" in texto:
            return "intel"
        return "desconhecido"

    @staticmethod
    def _parse_int_seguro(valor: str) -> int | None:
        """Converte string numérica inteira ou decimal arredondada retornando None em falha."""
        try:
            return int(float((valor or "").strip()))
        except (TypeError, ValueError):
            return None

    @classmethod
    def _consultar_nvidia_smi(cls, suporta_vulkan: bool) -> InfoGPU | None:
        """Consulta nvidia-smi para obter VRAM total, VRAM livre real e Compute Capability."""
        cmd = [
            "nvidia-smi",
            "--query-gpu=name,memory.total,memory.free,compute_cap",
            "--format=csv,noheader,nounits",
        ]
        try:
            res = subprocess.run(
                cmd,
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="ignore",
                check=False,
                creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0,
                timeout=4,
            )
        except Exception:
            return None

        if res.returncode != 0 or not (res.stdout or "").strip():
            return None

        melhor: InfoGPU | None = None
        for linha in res.stdout.splitlines():
            partes = [p.strip() for p in linha.split(",")]
            if len(partes) < 3:
                continue
            nome = partes[0]
            total_mb = cls._parse_int_seguro(partes[1])
            livre_mb = cls._parse_int_seguro(partes[2])
            if not nome or total_mb is None or livre_mb is None or total_mb <= 0:
                continue

            cap_str = partes[3] if len(partes) >= 4 else ""
            major = cls._parse_int_seguro(cap_str.split(".")[0]) if cap_str else None
            suporta_cuda = bool(major is not None and major >= 5)

            candidato = InfoGPU(
                disponivel=True,
                fabricante="nvidia",
                nome=nome,
                vram_total_mb=total_mb,
                vram_livre_mb=max(0, livre_mb),
                vram_estimada=False,
                suporta_vulkan=suporta_vulkan,
                suporta_cuda=suporta_cuda,
                compute_cap=cap_str,
            )
            if melhor is None or candidato.vram_livre_mb > melhor.vram_livre_mb:
                melhor = candidato

        return melhor

    @classmethod
    def _consultar_registro_windows(cls, suporta_vulkan: bool) -> InfoGPU | None:
        """Lê adaptadores de vídeo via winreg (QWORD 64 bits) sem limite de 4 GB do WMI."""
        if os.name != "nt":
            return None

        try:
            import winreg
        except ImportError:
            return None

        melhor: InfoGPU | None = None
        try:
            with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, cls._CHAVE_VIDEO_WIN) as chave_pai:
                for idx in range(16):
                    try:
                        with winreg.OpenKey(chave_pai, f"{idx:04d}") as sub:
                            nome = cls._ler_valor_registro(winreg, sub, "DriverDesc") or cls._ler_valor_registro(
                                winreg, sub, "AdapterString"
                            )
                            if not isinstance(nome, str) or not nome.strip():
                                continue
                            nome_limpo = nome.strip()
                            nome_lower = nome_limpo.lower()
                            if any(termo in nome_lower for termo in cls.ADAPTADORES_IGNORADOS):
                                continue

                            raw_mem = cls._ler_valor_registro(winreg, sub, "HardwareInformation.qwMemorySize")
                            if raw_mem is None:
                                raw_mem = cls._ler_valor_registro(winreg, sub, "HardwareInformation.MemorySize")
                            total_bytes = (
                                int.from_bytes(raw_mem, "little")
                                if isinstance(raw_mem, (bytes, bytearray))
                                else (int(raw_mem) if isinstance(raw_mem, int) else 0)
                            )
                            total_mb = total_bytes // (1024 * 1024)
                            if total_mb <= 0:
                                continue

                            if total_mb < 1536:
                                livre_mb = max(0, total_mb - 256)
                            else:
                                livre_mb = max(0, total_mb - min(700, int(total_mb * 0.25)))

                            fabricante = cls._inferir_fabricante(nome_limpo)
                            candidato = InfoGPU(
                                disponivel=True,
                                fabricante=fabricante,
                                nome=nome_limpo,
                                vram_total_mb=total_mb,
                                vram_livre_mb=livre_mb,
                                vram_estimada=True,
                                suporta_vulkan=suporta_vulkan,
                                suporta_cuda=(fabricante == "nvidia" and total_mb >= 1024),
                            )
                            if melhor is None or candidato.vram_total_mb > melhor.vram_total_mb:
                                melhor = candidato
                    except OSError:
                        continue
        except OSError:
            return None

        return melhor

    @staticmethod
    def _ler_valor_registro(winreg_mod, subchave, nome_valor: str):
        """Lê um valor do Registro do Windows retornando None quando ausente."""
        try:
            valor, _ = winreg_mod.QueryValueEx(subchave, nome_valor)
            return valor
        except OSError:
            return None

    @classmethod
    def detectar(cls) -> InfoGPU:
        """Executa a detecção consolidada de GPU priorizando telemetria real da NVIDIA."""
        suporta_vk = cls.verificar_driver_vulkan()
        gpu_nvidia = cls._consultar_nvidia_smi(suporta_vk)
        if gpu_nvidia is not None:
            return gpu_nvidia

        gpu_reg = cls._consultar_registro_windows(suporta_vk)
        if gpu_reg is not None:
            return gpu_reg

        return InfoGPU(
            disponivel=False,
            fabricante="desconhecido",
            nome="",
            vram_total_mb=0,
            vram_livre_mb=0,
            vram_estimada=False,
            suporta_vulkan=suporta_vk,
            suporta_cuda=False,
        )

    @classmethod
    def cabe_na_vram(cls, modelo_id: str, info_gpu: InfoGPU) -> tuple[bool, str]:
        """Valida se o modelo selecionado cabe integralmente na VRAM livre (offload completo)."""
        if not info_gpu.disponivel:
            return False, "diag_gpu_nao_detectada"
        if not (info_gpu.suporta_vulkan or info_gpu.suporta_cuda):
            return False, "diag_gpu_sem_backend"
        custo_mb = cls.ORCAMENTO_VRAM_MB.get((modelo_id or "").lower(), 2100)
        if info_gpu.vram_livre_mb < custo_mb:
            return False, "diag_gpu_vram_insuficiente"
        return True, "diag_gpu_offload_ok"
