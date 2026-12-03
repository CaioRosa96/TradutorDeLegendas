"""Testes unitários offline para extração streaming de pesos .bin e download seguro do runtime GPU."""
from __future__ import annotations

import hashlib
import io
import os
import zipfile

import httpx
import pytest

from tradutor.config import GerenciadorConfig
from tradutor.transcritores.repositorio_modelos import RepositorioModelosWhisper
from tradutor.transcritores.repositorio_runtime_gpu import (
    ExcecaoRuntimeGpuNaoPublicado,
    RepositorioRuntimeGpu,
)


def _criar_zip_bytes(arquivos: dict[str, bytes]) -> bytes:
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w", compression=zipfile.ZIP_STORED) as zf:
        for nome, conteudo in arquivos.items():
            zf.writestr(nome, conteudo)
    return buf.getvalue()


def test_garantir_arquivo_modelo_ggml_extrai_streaming_da_raiz_llamafile(tmp_path, mocker):
    """Extrai ggml-small.bin da raiz do .llamafile sem prefixo /zip/ e sem deixar arquivo .part."""
    bin_dir = tmp_path / "bin"
    bin_dir.mkdir()
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_EXECUCAO", str(tmp_path))
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_RECURSOS", str(tmp_path))

    conteudo_peso = b"GGML_PESO_SIMULADO_" * 200
    llamafile_fake = bin_dir / "whisper-small.exe"
    llamafile_fake.write_bytes(
        _criar_zip_bytes(
            {
                ".args": b"-m\n/zip/ggml-small.bin\n",
                "ggml-small.bin": conteudo_peso,
            }
        )
    )

    progresso = []
    caminho_bin = RepositorioModelosWhisper.garantir_arquivo_modelo_ggml(
        "small",
        progresso_cb=lambda c, t: progresso.append((c, t)),
    )

    assert caminho_bin == os.path.abspath(str(bin_dir / "ggml-small.bin"))
    assert os.path.isfile(caminho_bin)
    assert open(caminho_bin, "rb").read() == conteudo_peso
    assert not os.path.exists(f"{caminho_bin}.part")
    assert progresso and progresso[-1][0] == len(conteudo_peso)


def test_baixar_runtime_gpu_vulkan_valida_sha256_e_nivela_pasta(tmp_path, mocker):
    """Baixa pacote Vulkan via httpx.MockTransport, valida SHA-256 e extrai whisper-cli.exe + ggml-vulkan.dll."""
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_EXECUCAO", str(tmp_path))
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_RECURSOS", str(tmp_path))

    zip_bytes = _criar_zip_bytes(
        {
            "whisper-vulkan/whisper-cli.exe": b"EXE_VULKAN",
            "whisper-vulkan/ggml-vulkan.dll": b"DLL_VULKAN",
        }
    )
    sha_ok = hashlib.sha256(zip_bytes).hexdigest()

    def _handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(
            200,
            content=zip_bytes,
            headers={"content-length": str(len(zip_bytes))},
        )

    transport = httpx.MockTransport(_handler)
    progresso = []
    exe = RepositorioRuntimeGpu.baixar_runtime_gpu(
        "vulkan",
        progresso_cb=lambda b, t: progresso.append((b, t)),
        url_override="https://github.com/CaioRosa96/TradutorDeLegendas/releases/download/v2.12.0/whisper-vulkan-win-x64.zip",
        sha256_esperado=sha_ok,
        transport=transport,
    )

    assert os.path.isfile(exe)
    assert os.path.basename(exe) == "whisper-cli.exe"
    assert os.path.isfile(tmp_path / "bin" / "gpu-vulkan" / "ggml-vulkan.dll")
    assert not os.path.exists(tmp_path / "bin" / "whisper-vulkan-win-x64.zip.part")
    assert RepositorioRuntimeGpu.resolver_executavel_gpu("auto") == (exe, "vulkan")
    assert progresso


def test_baixar_runtime_gpu_rejeita_sha256_divergente_e_zip_slip(tmp_path, mocker):
    """Aborta imediatamente quando SHA-256 diverge ou quando o ZIP tenta escapar do destino (Zip Slip)."""
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_EXECUCAO", str(tmp_path))
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_RECURSOS", str(tmp_path))

    zip_valido = _criar_zip_bytes({"whisper-cli.exe": b"1", "ggml-vulkan.dll": b"2"})
    transport = httpx.MockTransport(lambda _r: httpx.Response(200, content=zip_valido))

    with pytest.raises(ValueError, match="SHA-256 divergente"):
        RepositorioRuntimeGpu.baixar_runtime_gpu(
            "vulkan",
            url_override="https://github.com/CaioRosa96/TradutorDeLegendas/releases/download/v2.12.0/x.zip",
            sha256_esperado="0" * 64,
            transport=transport,
        )
    assert not os.path.exists(tmp_path / "bin" / "whisper-vulkan-win-x64.zip.part")

    zip_malicioso = _criar_zip_bytes({"../fora.dll": b"evil", "whisper-cli.exe": b"1", "ggml-vulkan.dll": b"2"})
    arq_zip = tmp_path / "malicioso.zip"
    arq_zip.write_bytes(zip_malicioso)
    with pytest.raises(ValueError, match="Zip Slip"):
        RepositorioRuntimeGpu.extrair_zip_seguro(str(arq_zip), str(tmp_path / "bin" / "gpu-vulkan"))
    assert not os.path.exists(tmp_path / "bin" / "fora.dll")


def test_baixar_runtime_gpu_rejeita_backend_diferente_de_vulkan_mas_detecta_cuda_manual(tmp_path, mocker):
    """Bloqueia download automático de CUDA (decisão Q1) e detecta CUDA instalado manualmente em bin/gpu-cuda/."""
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_EXECUCAO", str(tmp_path))
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_RECURSOS", str(tmp_path))

    with pytest.raises(ValueError, match="vulkan"):
        RepositorioRuntimeGpu.baixar_runtime_gpu("cuda")

    pasta_cuda = tmp_path / "bin" / "gpu-cuda"
    pasta_cuda.mkdir(parents=True)
    exe_cuda = pasta_cuda / "whisper-cli.exe"
    exe_cuda.write_bytes(b"exe")
    (pasta_cuda / "ggml-cuda.dll").write_bytes(b"dll")

    assert RepositorioRuntimeGpu.resolver_executavel_gpu("auto") == (os.path.abspath(str(exe_cuda)), "cuda")
    assert RepositorioRuntimeGpu.esta_runtime_instalado("cuda") is True


def test_obter_metadados_release_lanca_excecao_tipada_quando_nao_publicado():
    """Lança ExcecaoRuntimeGpuNaoPublicado quando nenhuma release contém o pacote Vulkan."""
    releases_sem_vulkan = [
        {"tag_name": "v2.11.0", "assets": [{"name": "TradutorLegendas.exe"}]},
    ]
    transport = httpx.MockTransport(lambda _r: httpx.Response(200, json=releases_sem_vulkan))
    with httpx.Client(transport=transport) as client:
        with pytest.raises(ExcecaoRuntimeGpuNaoPublicado):
            RepositorioRuntimeGpu.obter_metadados_release_vulkan(client=client)
