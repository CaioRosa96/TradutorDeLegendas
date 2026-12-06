"""Servico de verificacao, validacao SHA-256 e auto-update --onedir via GitHub Releases."""
from __future__ import annotations

import os
import re
import sys
from collections.abc import Callable, Mapping
from dataclasses import dataclass
from typing import Any

import requests

from .aplicador_atualizacao import (
    HOSTS_GITHUB_PERMITIDOS,
    AplicadorAtualizacaoOnedir,
    ErroAtualizacao,
    PlanoAtualizacaoOnedir,
    calcular_sha256_arquivo,
    extrair_zip_seguro,
    parsear_sha256sums,
    validar_url_github_https,
    verificar_sha256,
)
from .versao import InfoVersao

__all__ = [
    "HOSTS_GITHUB_PERMITIDOS",
    "AplicadorAtualizacaoOnedir",
    "ErroAtualizacao",
    "PlanoAtualizacaoOnedir",
    "ResultadoAtualizacao",
    "VerificadorAtualizacao",
    "calcular_sha256_arquivo",
    "extrair_zip_seguro",
    "parsear_sha256sums",
    "validar_url_github_https",
    "verificar_sha256",
]


@dataclass(frozen=True, slots=True)
class ResultadoAtualizacao:
    """Value Object imutavel com diagnostico de versao e metadados SHA-256 da release."""

    sucesso: bool
    atualizacao_disponivel: bool
    versao_atual: str
    versao_remota: str
    url_download: str
    erro: str = ""
    nome_asset: str = ""
    url_asset: str = ""
    sha256_esperado: str = ""
    pode_auto_atualizar: bool = False


def _selecionar_asset_onedir(assets: list[dict[str, Any]]) -> tuple[str, str]:
    """Localiza o pacote .zip portatil --onedir principal na lista de assets da release."""
    filtros = (
        lambda n: n.startswith("tradutorlegendas-v") and n.endswith("-win64.zip"),
        lambda n: n.startswith("tradutorlegendas") and "classico" not in n and n.endswith(".zip"),
    )
    for filtro in filtros:
        for asset in assets:
            nome = str(asset.get("name") or "").strip()
            url = str(asset.get("browser_download_url") or "").strip()
            if nome and url and filtro(nome.lower()):
                return nome, url
    return "", ""


class VerificadorAtualizacao:
    """Consulta a ultima release publicada no GitHub, resolve SHA-256 e aplica update --onedir."""

    VERSAO_ATUAL = InfoVersao.NUMERO
    URL_REPOSITORIO = "https://github.com/CaioRosa96/TradutorDeLegendas"
    URL_PERFIL_AUTOR = "https://github.com/CaioRosa96"
    URL_API_ULTIMA_RELEASE = (
        "https://api.github.com/repos/CaioRosa96/TradutorDeLegendas/releases/latest"
    )
    TIMEOUT_SEGUNDOS = 8

    @staticmethod
    def normalizar_versao(tag: str) -> tuple[int, ...]:
        """Extrai a tupla numerica (major, minor, patch) de uma tag como 'v2.14.0'."""
        limpa = (tag or "").strip().lstrip("vV").split("-")[0]
        partes = [int(p) for p in re.findall(r"\d+", limpa)]
        if not partes:
            return (0, 0, 0)
        while len(partes) < 3:
            partes.append(0)
        return tuple(partes[:3])

    @staticmethod
    def executando_onedir(diretorio_app: str | None = None) -> bool:
        """Indica se o processo roda em distribuicao compilada --onedir (com _internal/)."""
        if not getattr(sys, "frozen", False):
            return False
        base = diretorio_app or os.path.dirname(os.path.abspath(sys.executable))
        return os.path.isdir(os.path.join(base, "_internal"))

    @classmethod
    def _resolver_sha256_asset(
        cls,
        dados_release: Mapping[str, Any],
        nome_asset: str,
        cabecalhos: dict[str, str],
    ) -> str:
        if not nome_asset:
            return ""
        assets = dados_release.get("assets")
        if not isinstance(assets, list):
            return ""
        alvo_lower = os.path.basename(nome_asset).lower()

        for asset in assets:
            nome = str(asset.get("name") or "").strip().lower()
            url_sums = str(asset.get("browser_download_url") or "").strip()
            if nome in ("sha256sums.txt", "sha256sums") and url_sums:
                try:
                    validar_url_github_https(url_sums)
                    resp = requests.get(url_sums, headers=cabecalhos, timeout=cls.TIMEOUT_SEGUNDOS)
                    if getattr(resp, "status_code", 0) == 200:
                        mapa = parsear_sha256sums(getattr(resp, "text", ""))
                        if alvo_lower in mapa:
                            return mapa[alvo_lower]
                except Exception:
                    break

        for asset in assets:
            if str(asset.get("name") or "").strip().lower() != alvo_lower:
                continue
            digest = str(asset.get("digest") or "").strip().lower().removeprefix("sha256:")
            if len(digest) == 64 and all(c in "0123456789abcdef" for c in digest):
                return digest
        return ""

    @classmethod
    def verificar(
        cls,
        versao_atual: str = VERSAO_ATUAL,
        diretorio_app: str | None = None,
    ) -> ResultadoAtualizacao:
        """Consulta releases/latest do GitHub e extrai metadados SHA-256 quando disponiveis."""
        versao_base = (versao_atual or cls.VERSAO_ATUAL).strip().lstrip("vV")
        cabecalhos = {
            "Accept": "application/vnd.github+json",
            "User-Agent": f"TradutorDeLegendas/{versao_base}",
        }
        try:
            resposta = requests.get(
                cls.URL_API_ULTIMA_RELEASE,
                headers=cabecalhos,
                timeout=cls.TIMEOUT_SEGUNDOS,
            )
            if resposta.status_code != 200:
                return ResultadoAtualizacao(
                    sucesso=False,
                    atualizacao_disponivel=False,
                    versao_atual=f"v{versao_base}",
                    versao_remota="",
                    url_download=f"{cls.URL_REPOSITORIO}/releases",
                    erro=f"HTTP {resposta.status_code}",
                )

            dados = resposta.json()
            tag_remota = str(dados.get("tag_name") or "").strip()
            url_html = str(dados.get("html_url") or f"{cls.URL_REPOSITORIO}/releases").strip()
            if not tag_remota:
                return ResultadoAtualizacao(
                    sucesso=False,
                    atualizacao_disponivel=False,
                    versao_atual=f"v{versao_base}",
                    versao_remota="",
                    url_download=url_html,
                    erro="Tag ausente na resposta",
                )

            disponivel = cls.normalizar_versao(tag_remota) > cls.normalizar_versao(versao_base)
            tag_fmt = tag_remota if tag_remota.lower().startswith("v") else f"v{tag_remota}"
            assets = dados.get("assets") if isinstance(dados.get("assets"), list) else []
            nome_asset, url_asset = _selecionar_asset_onedir(assets) if disponivel else ("", "")
            sha256 = cls._resolver_sha256_asset(dados, nome_asset, cabecalhos) if nome_asset else ""

            pasta_alvo = diretorio_app or os.path.dirname(os.path.abspath(sys.executable))
            pode_auto = bool(
                disponivel
                and url_asset
                and sha256
                and cls.executando_onedir(pasta_alvo)
                and AplicadorAtualizacaoOnedir.verificar_permissao_escrita(pasta_alvo)
            )
            return ResultadoAtualizacao(
                sucesso=True,
                atualizacao_disponivel=disponivel,
                versao_atual=f"v{versao_base}",
                versao_remota=tag_fmt,
                url_download=url_html,
                nome_asset=nome_asset,
                url_asset=url_asset,
                sha256_esperado=sha256,
                pode_auto_atualizar=pode_auto,
            )
        except Exception as exc:
            return ResultadoAtualizacao(
                sucesso=False,
                atualizacao_disponivel=False,
                versao_atual=f"v{versao_base}",
                versao_remota="",
                url_download=f"{cls.URL_REPOSITORIO}/releases",
                erro=str(exc),
            )

    @classmethod
    def aplicar_atualizacao_onedir(
        cls,
        resultado: ResultadoAtualizacao,
        diretorio_app: str,
        aplicador: AplicadorAtualizacaoOnedir | None = None,
        usar_script_externo: bool = False,
        ao_progredir: Callable[[float], None] | None = None,
        cancelado: Callable[[], bool] | None = None,
    ) -> PlanoAtualizacaoOnedir:
        """Baixa, valida SHA-256 e aplica a atualizacao --onedir (direta ou via script .cmd)."""
        if not resultado.atualizacao_disponivel or not resultado.url_asset:
            raise ErroAtualizacao("Nenhuma atualizacao --onedir valida disponivel.")
        inst = aplicador or AplicadorAtualizacaoOnedir()
        plano = inst.preparar_atualizacao(
            url_asset=resultado.url_asset,
            sha256_esperado=resultado.sha256_esperado,
            versao_destino=resultado.versao_remota,
            diretorio_app=diretorio_app,
            ao_progredir=ao_progredir,
            cancelado=cancelado,
        )
        if usar_script_externo:
            caminho_cmd = inst.gerar_script_substituicao(plano, os.getpid())
            inst.disparar_script_substituicao(caminho_cmd)
        else:
            inst.aplicar_em_diretorio(plano)
        return plano
