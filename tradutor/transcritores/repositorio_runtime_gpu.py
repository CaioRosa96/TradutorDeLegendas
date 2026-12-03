"""Gerenciador de download, verificação SHA-256 e resolução de runtimes GPU (Vulkan/CUDA)."""
from __future__ import annotations

import hashlib
import os
import re
import shutil
import zipfile
from typing import Final

import httpx

from .repositorio_modelos import RepositorioModelosWhisper


class ExcecaoRuntimeGpuNaoPublicado(RuntimeError):
    """Indica que o pacote oficial do runtime GPU ainda não foi publicado nas releases."""


class RepositorioRuntimeGpu:
    """Gerencia a instalação segura do runtime GPU portátil (Vulkan) e detecção de CUDA manual."""

    REPO_OFICIAL: Final[str] = "CaioRosa96/TradutorDeLegendas"
    URL_API_RELEASES: Final[str] = f"https://api.github.com/repos/{REPO_OFICIAL}/releases"
    NOME_ASSET_VULKAN: Final[str] = "whisper-vulkan-win-x64.zip"
    PREFIXOS_URL_PERMITIDOS: Final[tuple[str, ...]] = (
        f"https://github.com/{REPO_OFICIAL}/releases/download/",
        "https://objects.githubusercontent.com/",
    )
    _PADRAO_SHA256: Final[re.Pattern[str]] = re.compile(r"^[0-9a-fA-F]{64}$")

    @classmethod
    def obter_pasta_runtime(cls, backend: str) -> str:
        """Retorna o diretório em bin/ destinado ao backend GPU informado."""
        return os.path.join(RepositorioModelosWhisper.obter_pasta_bin(), f"gpu-{backend}")

    @classmethod
    def _validar_pasta_runtime(cls, pasta: str, backend: str) -> str | None:
        """Valida a presença de whisper-cli.exe e das DLLs do backend dentro da pasta."""
        if not os.path.isdir(pasta):
            return None
        exe = os.path.join(pasta, "whisper-cli.exe")
        if not os.path.isfile(exe):
            return None

        arquivos = {nome.lower() for nome in os.listdir(pasta)}
        if backend == "vulkan":
            if "ggml-vulkan.dll" in arquivos:
                return os.path.abspath(exe)
            return None

        if backend == "cuda":
            tem_cuda = any(
                nome == "ggml-cuda.dll" or nome.startswith("cublas64_") and nome.endswith(".dll")
                for nome in arquivos
            )
            return os.path.abspath(exe) if tem_cuda else None

        return None

    @classmethod
    def resolver_executavel_gpu(cls, backend_preferido: str = "auto") -> tuple[str, str] | None:
        """Resolve (caminho_whisper_cli, backend) conforme preferência e disponibilidade em bin/."""
        ordem = ("vulkan", "cuda") if backend_preferido in ("", "auto") else (backend_preferido,)
        for backend in ordem:
            if backend not in ("vulkan", "cuda"):
                continue
            pasta = cls.obter_pasta_runtime(backend)
            exe = cls._validar_pasta_runtime(pasta, backend)
            if exe:
                return exe, backend
        return None

    @classmethod
    def esta_runtime_instalado(cls, backend: str = "auto") -> bool:
        """Indica se há um runtime GPU funcional instalado em bin/gpu-*."""
        return cls.resolver_executavel_gpu(backend) is not None

    @classmethod
    def _extrair_sha256_valido(cls, valor: str) -> str | None:
        """Normaliza digest no formato 'sha256:<hex>' ou '<hex>' e valida 64 dígitos hexadecimais."""
        limpo = (valor or "").strip().lower()
        if limpo.startswith("sha256:"):
            limpo = limpo[7:].strip()
        return limpo if cls._PADRAO_SHA256.match(limpo) else None

    @classmethod
    def _ler_sha256sums_release(
        cls,
        assets: list[dict],
        nome_alvo: str,
        client: httpx.Client,
    ) -> str | None:
        """Consulta SHA256SUMS.txt da release caso o campo digest da API não esteja preenchido."""
        asset_sums = next((a for a in assets if str(a.get("name") or "") == "SHA256SUMS.txt"), None)
        if not asset_sums:
            return None
        url_sums = str(asset_sums.get("browser_download_url") or "")
        if not url_sums.startswith(cls.PREFIXOS_URL_PERMITIDOS):
            return None

        resp = client.get(url_sums)
        resp.raise_for_status()
        for linha in resp.text.splitlines():
            partes = linha.strip().split()
            if len(partes) >= 2 and partes[-1].lstrip("*") == nome_alvo:
                return cls._extrair_sha256_valido(partes[0])
        return None

    @classmethod
    def obter_metadados_release_vulkan(cls, client: httpx.Client | None = None) -> tuple[str, str]:
        """Obtém URL oficial e SHA-256 do pacote Vulkan a partir de env ou GitHub Releases."""
        url_env = (os.environ.get("TDL_WHISPER_VULKAN_URL") or "").strip()
        sha_env = cls._extrair_sha256_valido(os.environ.get("TDL_WHISPER_VULKAN_SHA256") or "")
        if url_env:
            if not sha_env:
                raise ValueError("TDL_WHISPER_VULKAN_SHA256 inválido ou ausente para TDL_WHISPER_VULKAN_URL.")
            return url_env, sha_env

        proprio_client = client is None
        sessao = client or httpx.Client(follow_redirects=True, timeout=15.0)
        try:
            resp = sessao.get(
                f"{cls.URL_API_RELEASES}?per_page=10",
                headers={"Accept": "application/vnd.github+json"},
            )
            resp.raise_for_status()
            releases = resp.json()
            if not isinstance(releases, list):
                raise RuntimeError("Resposta inesperada da API de releases do GitHub.")

            for rel in releases:
                assets = rel.get("assets") or []
                asset_vk = next((a for a in assets if str(a.get("name") or "") == cls.NOME_ASSET_VULKAN), None)
                if not asset_vk:
                    continue
                url_dl = str(asset_vk.get("browser_download_url") or "").strip()
                if not url_dl.startswith(cls.PREFIXOS_URL_PERMITIDOS):
                    raise ValueError(f"URL de runtime fora da origem oficial permitida: {url_dl}")

                sha = cls._extrair_sha256_valido(str(asset_vk.get("digest") or ""))
                if not sha:
                    sha = cls._ler_sha256sums_release(assets, cls.NOME_ASSET_VULKAN, sessao)
                if not sha:
                    raise ValueError(f"Checksum SHA-256 ausente para '{cls.NOME_ASSET_VULKAN}'.")
                return url_dl, sha

            raise ExcecaoRuntimeGpuNaoPublicado(
                f"Pacote '{cls.NOME_ASSET_VULKAN}' ainda não publicado nas releases oficiais de {cls.REPO_OFICIAL}."
            )
        finally:
            if proprio_client:
                sessao.close()

    @classmethod
    def extrair_zip_seguro(cls, caminho_zip: str, pasta_destino: str) -> None:
        """Extrai o pacote ZIP validando Zip Slip e nivelando subpasta raiz se necessário."""
        destino_abs = os.path.abspath(pasta_destino)
        stage_abs = os.path.abspath(f"{destino_abs}_tmp")
        if os.path.exists(stage_abs):
            shutil.rmtree(stage_abs, ignore_errors=True)
        os.makedirs(stage_abs, exist_ok=True)

        try:
            with zipfile.ZipFile(caminho_zip, "r") as zf:
                for info in zf.infolist():
                    alvo_abs = os.path.abspath(os.path.join(stage_abs, info.filename))
                    if os.path.commonpath([stage_abs, alvo_abs]) != stage_abs:
                        raise ValueError(f"Entrada ZIP maliciosa detectada (Zip Slip): {info.filename}")
                    if info.is_dir():
                        os.makedirs(alvo_abs, exist_ok=True)
                        continue
                    os.makedirs(os.path.dirname(alvo_abs), exist_ok=True)
                    with zf.open(info, "r") as src, open(alvo_abs, "wb") as dst:
                        shutil.copyfileobj(src, dst, length=1024 * 256)

            itens = os.listdir(stage_abs)
            if len(itens) == 1:
                sub = os.path.join(stage_abs, itens[0])
                if os.path.isdir(sub) and os.path.isfile(os.path.join(sub, "whisper-cli.exe")):
                    for nome in os.listdir(sub):
                        shutil.move(os.path.join(sub, nome), os.path.join(stage_abs, nome))
                    os.rmdir(sub)

            if not cls._validar_pasta_runtime(stage_abs, "vulkan"):
                raise ValueError("Pacote GPU inválido: whisper-cli.exe ou ggml-vulkan.dll ausente após extração.")

            if os.path.exists(destino_abs):
                shutil.rmtree(destino_abs)
            os.makedirs(os.path.dirname(destino_abs), exist_ok=True)
            os.replace(stage_abs, destino_abs)
        except Exception:
            if os.path.exists(stage_abs):
                shutil.rmtree(stage_abs, ignore_errors=True)
            raise

    @classmethod
    def baixar_runtime_gpu(
        cls,
        backend: str = "vulkan",
        progresso_cb=None,
        cancelado_cb=None,
        url_override: str | None = None,
        sha256_esperado: str | None = None,
        transport: httpx.BaseTransport | None = None,
    ) -> str:
        """Baixa o runtime Vulkan em streaming, valida SHA-256 e extrai para bin/gpu-vulkan/."""
        if backend != "vulkan":
            raise ValueError(
                "Download automático suportado apenas para o backend 'vulkan'. "
                "Para CUDA, instale manualmente em bin/gpu-cuda/."
            )

        pasta_bin = RepositorioModelosWhisper.obter_pasta_bin()
        os.makedirs(pasta_bin, exist_ok=True)
        caminho_part = os.path.join(pasta_bin, f"{cls.NOME_ASSET_VULKAN}.part")
        pasta_destino = cls.obter_pasta_runtime("vulkan")

        with httpx.Client(follow_redirects=True, timeout=60.0, transport=transport) as client:
            if url_override:
                url_dl = url_override
                sha_alvo = cls._extrair_sha256_valido(sha256_esperado or "")
                if not sha_alvo:
                    raise ValueError("Checksum SHA-256 esperado inválido ou ausente.")
            else:
                url_dl, sha_alvo = cls.obter_metadados_release_vulkan(client=client)

            hasher = hashlib.sha256()
            try:
                with client.stream("GET", url_dl) as resp:
                    resp.raise_for_status()
                    total_bytes = int(resp.headers.get("content-length") or 0)
                    baixados = 0

                    with open(caminho_part, "wb") as f:
                        for chunk in resp.iter_bytes(chunk_size=1024 * 256):
                            if cancelado_cb and cancelado_cb():
                                raise InterruptedError("Download do runtime GPU cancelado pelo usuário.")
                            if chunk:
                                f.write(chunk)
                                hasher.update(chunk)
                                baixados += len(chunk)
                                if progresso_cb and total_bytes > 0:
                                    progresso_cb(baixados, total_bytes)

                digest_obtido = hasher.hexdigest().lower()
                if digest_obtido != sha_alvo:
                    raise ValueError(
                        f"Checksum SHA-256 divergente para {cls.NOME_ASSET_VULKAN}: "
                        f"esperado {sha_alvo}, obtido {digest_obtido}."
                    )

                cls.extrair_zip_seguro(caminho_part, pasta_destino)
                return os.path.abspath(os.path.join(pasta_destino, "whisper-cli.exe"))
            finally:
                if os.path.exists(caminho_part):
                    try:
                        os.remove(caminho_part)
                    except OSError:
                        pass
