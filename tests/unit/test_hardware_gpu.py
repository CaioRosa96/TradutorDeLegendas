"""Testes unitários offline para detecção de GPU, leitura 64-bit e orçamento de VRAM."""
from __future__ import annotations

import builtins
import types
from types import SimpleNamespace

import pytest

from tradutor.transcritores.hardware_gpu import DetectorHardwareGPU, InfoGPU
from tradutor.transcritores.recomendador import PerfilHardwareMidia, RecomendadorModeloWhisper


def test_detectar_nvidia_smi_gtx_960_e_orcamento_vram(mocker):
    """Faz parsing de nvidia-smi e valida small (900 MB) aprovado vs medium (2100 MB) bloqueado em 1033 MB."""
    mocker.patch.object(DetectorHardwareGPU, "verificar_driver_vulkan", return_value=True)
    mocker.patch(
        "subprocess.run",
        return_value=SimpleNamespace(
            returncode=0,
            stdout="NVIDIA GeForce GTX 960, 2048, 1033, 5.2\n",
            stderr="",
        ),
    )

    info = DetectorHardwareGPU.detectar()
    assert info.disponivel is True
    assert info.fabricante == "nvidia"
    assert info.nome == "NVIDIA GeForce GTX 960"
    assert info.vram_total_mb == 2048
    assert info.vram_livre_mb == 1033
    assert info.vram_estimada is False
    assert info.suporta_vulkan is True
    assert info.suporta_cuda is True
    assert info.compute_cap == "5.2"

    assert DetectorHardwareGPU.cabe_na_vram("tiny", info) == (True, "diag_gpu_offload_ok")
    assert DetectorHardwareGPU.cabe_na_vram("small", info) == (True, "diag_gpu_offload_ok")
    assert DetectorHardwareGPU.cabe_na_vram("medium", info) == (False, "diag_gpu_vram_insuficiente")
    assert DetectorHardwareGPU.cabe_na_vram("large-v3", info) == (False, "diag_gpu_vram_insuficiente")


def test_detectar_fallback_registro_64bit_sem_overflow_4gb_e_filtro_virtual(mocker):
    """Lê qwMemorySize 64-bit (> 4 GB) para AMD/Intel e ignora adaptador virtual da Microsoft."""
    mocker.patch.object(DetectorHardwareGPU, "verificar_driver_vulkan", return_value=True)
    mocker.patch("subprocess.run", side_effect=FileNotFoundError("nvidia-smi ausente"))
    mocker.patch("tradutor.transcritores.hardware_gpu.os.name", "nt")

    entradas = {
        "0000": {
            "DriverDesc": "Microsoft Basic Render Driver",
            "HardwareInformation.qwMemorySize": 8 * 1024 * 1024 * 1024,
        },
        "0001": {
            "DriverDesc": "AMD Radeon RX 6700 XT",
            "HardwareInformation.qwMemorySize": (12 * 1024 * 1024 * 1024).to_bytes(8, "little"),
        },
    }

    class _FakeKey:
        def __init__(self, sub=""):
            self._sub = sub

        def __enter__(self):
            return self

        def __exit__(self, *args):
            return False

    def _fake_open_key(_root, path):
        if path.endswith("0000") or path.endswith("0001"):
            return _FakeKey(path)
        if path == DetectorHardwareGPU._CHAVE_VIDEO_WIN:
            return _FakeKey("")
        raise OSError("not found")

    def _fake_query(key, nome):
        dados = entradas.get(key._sub, {})
        if nome not in dados:
            raise OSError("missing")
        return dados[nome], 11

    fake_winreg = types.SimpleNamespace(
        HKEY_LOCAL_MACHINE=1,
        OpenKey=_fake_open_key,
        QueryValueEx=_fake_query,
    )

    real_import = builtins.__import__

    def _import_mock(name, *args, **kwargs):
        if name == "winreg":
            return fake_winreg
        return real_import(name, *args, **kwargs)

    mocker.patch.object(builtins, "__import__", side_effect=_import_mock)

    info = DetectorHardwareGPU.detectar()
    assert info.disponivel is True
    assert info.fabricante == "amd"
    assert info.nome == "AMD Radeon RX 6700 XT"
    assert info.vram_total_mb == 12288
    assert info.vram_livre_mb == 12288 - 700
    assert info.vram_estimada is True
    assert info.suporta_vulkan is True
    assert info.suporta_cuda is False
    assert DetectorHardwareGPU.cabe_na_vram("large-v3", info) == (True, "diag_gpu_offload_ok")


def test_cabe_na_vram_rejeita_sem_gpu_ou_sem_backend():
    """Garante motivos específicos quando não há GPU ou nenhum backend gráfico está disponível."""
    sem_gpu = InfoGPU(disponivel=False, fabricante="desconhecido", nome="", vram_total_mb=0, vram_livre_mb=0)
    assert DetectorHardwareGPU.cabe_na_vram("small", sem_gpu) == (False, "diag_gpu_nao_detectada")

    sem_backend = InfoGPU(
        disponivel=True,
        fabricante="intel",
        nome="Intel Arc A750",
        vram_total_mb=8192,
        vram_livre_mb=7000,
        suporta_vulkan=False,
        suporta_cuda=False,
    )
    assert DetectorHardwareGPU.cabe_na_vram("small", sem_backend) == (False, "diag_gpu_sem_backend")


def test_recomendador_ajusta_medium_para_small_quando_vram_limita_offload():
    """Quando cena densa sugere medium mas VRAM livre só comporta small, ajusta recomendação para GPU."""
    perfil = PerfilHardwareMidia(
        duracao_segundos=60.0,
        canais_audio=6,
        proporcao_silencio=0.02,
        ram_livre_gb=16.0,
        gpu_nome="NVIDIA GeForce GTX 960",
        gpu_fabricante="nvidia",
        vram_total_mb=2048,
        vram_livre_mb=1033,
        pode_usar_gpu=True,
    )
    rec, alt, motivo = RecomendadorModeloWhisper.decidir_modelo_perfil(perfil)
    assert rec == "small"
    assert alt == "medium"
    assert motivo == "diag_motivo_gpu_ajuste_vram"
