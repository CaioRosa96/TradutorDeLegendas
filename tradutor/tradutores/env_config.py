"""Leitura segura de variáveis de ambiente/.env e sanitização de segredos em logs."""
from __future__ import annotations

import os
import re
from collections.abc import Sequence
from urllib.parse import urlparse

from ..config import GerenciadorConfig

_PADROES_SEGREDO = (
    re.compile(r"(Bearer\s+)[^\s\"']+", re.IGNORECASE),
    re.compile(r"(DeepL-Auth-Key\s+)[^\s\"']+", re.IGNORECASE),
    re.compile(r"(x-goog-api-key:\s*)[^\s\"']+", re.IGNORECASE),
    re.compile(r"([?&]key=)[^&\s\"']+", re.IGNORECASE),
)


def _caminho_env_padrao() -> str:
    return os.path.join(GerenciadorConfig.DIRETORIO_EXECUCAO, ".env")


def carregar_env_local(caminho_env: str | None = None) -> dict[str, str]:
    """Lê pares CHAVE=VALOR de um arquivo .env local sem sobrescrever o ambiente do SO."""
    caminho = caminho_env or _caminho_env_padrao()
    if not caminho or not os.path.isfile(caminho):
        return {}

    variaveis: dict[str, str] = {}
    try:
        with open(caminho, encoding="utf-8") as f:
            for linha in f:
                bruta = linha.strip()
                if not bruta or bruta.startswith("#") or "=" not in bruta:
                    continue
                chave, valor = bruta.split("=", 1)
                chave = chave.strip()
                valor = valor.strip()
                if len(valor) >= 2 and valor[0] == valor[-1] and valor[0] in ('"', "'"):
                    valor = valor[1:-1]
                if chave:
                    variaveis[chave] = valor
    except OSError:
        return {}
    return variaveis


def obter_variavel_ambiente(
    nome: str,
    padrao: str = "",
    caminho_env: str | None = None,
) -> str:
    """Obtém variável priorizando os.environ do sistema operacional sobre o arquivo .env local."""
    valor_so = os.environ.get(nome)
    if valor_so is not None and valor_so.strip():
        return valor_so.strip()

    env_local = carregar_env_local(caminho_env)
    valor_arquivo = env_local.get(nome, "")
    if valor_arquivo.strip():
        return valor_arquivo.strip()
    return padrao


def sanitizar_erro_http(texto: str, segredos: Sequence[str] = ()) -> str:
    """Remove qualquer ocorrência de chaves, tokens ou cabeçalhos sensíveis de mensagens."""
    resultado = str(texto or "")
    for segredo in segredos:
        if segredo and len(segredo) >= 4:
            resultado = resultado.replace(segredo, "[REDACTED]")
    for padrao in _PADROES_SEGREDO:
        resultado = padrao.sub(r"\1[REDACTED]", resultado)
    return resultado


def eh_host_local(url: str) -> bool:
    """Retorna True quando o endpoint aponta para loopback local (localhost, 127.0.0.1, ::1)."""
    parsed = urlparse((url or "").strip())
    host = (parsed.hostname or "").lower()
    return host in ("localhost", "127.0.0.1", "::1")


def status_credenciais_provedor(
    provedor: str,
    caminho_env: str | None = None,
) -> tuple[bool, str]:
    """Retorna (disponivel, nome_variavel_ou_escopo) sem jamais expor o valor do segredo."""
    prov = (provedor or "google").strip().lower()
    if prov == "google":
        return True, "google"
    if prov == "deepl":
        chave = obter_variavel_ambiente("TDL_DEEPL_API_KEY", "", caminho_env)
        return bool(chave), "TDL_DEEPL_API_KEY"
    if prov == "gemini":
        chave = obter_variavel_ambiente("TDL_GEMINI_API_KEY", "", caminho_env)
        return bool(chave), "TDL_GEMINI_API_KEY"
    if prov == "openai_compat":
        base_url = obter_variavel_ambiente("TDL_LLM_BASE_URL", "http://localhost:11434/v1", caminho_env)
        modelo = obter_variavel_ambiente("TDL_LLM_MODEL", "", caminho_env)
        chave = obter_variavel_ambiente("TDL_LLM_API_KEY", "", caminho_env)
        if not modelo:
            return False, "TDL_LLM_MODEL"
        if not eh_host_local(base_url) and not chave:
            return False, "TDL_LLM_API_KEY"
        return True, "TDL_LLM_BASE_URL"
    return False, prov
