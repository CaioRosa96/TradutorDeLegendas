"""Adaptador de tradução para endpoints compatíveis com OpenAI (Ollama, LM Studio, OpenAI)."""
from __future__ import annotations

import threading
import time

import httpx

from ..idiomas import Idiomas
from ..logger import app_logger
from .base import ExcecaoAutenticacaoProvedor, ITradutor
from .disjuntor import DisjuntorRede
from .env_config import eh_host_local, obter_variavel_ambiente, sanitizar_erro_http

_URL_LLM_PADRAO = "http://localhost:11434/v1"


class MotorTraducaoOpenAICompat(ITradutor):
    """Implementação do contrato ITradutor sobre /v1/chat/completions usando httpx."""

    def __init__(
        self,
        base_url: str = "",
        modelo: str = "",
        api_key: str | None = None,
        max_retries: int = 3,
        failure_threshold: int = 5,
        recovery_timeout: float = 60,
        transport: httpx.BaseTransport | None = None,
        timeout: httpx.Timeout | None = None,
        caminho_env: str | None = None,
    ):
        self._local = threading.local()
        url_cfg = base_url or obter_variavel_ambiente("TDL_LLM_BASE_URL", _URL_LLM_PADRAO, caminho_env)
        self._base_url = url_cfg.strip().rstrip("/") or _URL_LLM_PADRAO
        self._modelo = (modelo or obter_variavel_ambiente("TDL_LLM_MODEL", "", caminho_env)).strip()
        self._api_key = (
            api_key.strip()
            if api_key is not None
            else obter_variavel_ambiente("TDL_LLM_API_KEY", "", caminho_env)
        )
        self._max_retries = max(1, int(max_retries))
        self._transport = transport
        self._timeout = timeout or httpx.Timeout(45.0, connect=5.0)
        self._disjuntor = DisjuntorRede(
            failure_threshold=failure_threshold,
            recovery_timeout=recovery_timeout,
        )

    @property
    def identificador_cache(self) -> str:
        return f"openai_compat:{self._modelo}"

    def _get_client(self) -> httpx.Client:
        client = getattr(self._local, "client", None)
        if client is None:
            if self._transport is not None:
                client = httpx.Client(timeout=self._timeout, follow_redirects=True, transport=self._transport)
            else:
                client = httpx.Client(timeout=self._timeout, follow_redirects=True)
            self._local.client = client
        return client

    @staticmethod
    def _construir_instrucao(src_lang: str, dest_lang: str) -> str:
        origem = src_lang if src_lang and src_lang != "auto" else "detected source language"
        return (
            f"Translate subtitle lines from {origem} to '{dest_lang}'. "
            "Preserve the EXACT same number of lines separated by '\\n'. "
            "Keep tokens like TKGLOSS0T, HTML/ASS tags, and '\\N' or '\\n' escape markers intact. "
            "Output ONLY the translated lines with no markdown, numbering, or commentary."
        )

    def _validar_e_montar_requisicao(
        self, text: str, src_lang: str, dest_lang: str
    ) -> tuple[str, dict[str, str], dict[str, object]]:
        if not self._modelo:
            raise ValueError("Modelo LLM não configurado (defina TDL_LLM_MODEL ou --model).")
        if not eh_host_local(self._base_url) and not self._api_key:
            raise ExcecaoAutenticacaoProvedor(
                "Variável TDL_LLM_API_KEY obrigatória para endpoints remotos compatíveis com OpenAI."
            )

        dest_norm = Idiomas.normalizar_destino(dest_lang) or Idiomas.para_google(dest_lang)
        if not dest_norm or dest_norm == "auto":
            raise ValueError(f"Idioma de destino inválido para OpenAI-compat: '{dest_lang}'")

        endpoint = f"{self._base_url}/chat/completions"
        headers = {"Content-Type": "application/json"}
        if self._api_key:
            headers["Authorization"] = f"Bearer {self._api_key}"

        body: dict[str, object] = {
            "model": self._modelo,
            "temperature": 0.1,
            "messages": [
                {"role": "system", "content": self._construir_instrucao(src_lang, dest_norm)},
                {"role": "user", "content": text},
            ],
        }
        return endpoint, headers, body

    def _requisitar_llm(self, endpoint: str, headers: dict[str, str], body: dict[str, object]) -> str:
        resp = self._get_client().post(endpoint, headers=headers, json=body)
        if resp.status_code in (401, 403):
            raise ExcecaoAutenticacaoProvedor(
                f"Credencial rejeitada pelo endpoint LLM (HTTP {resp.status_code})."
            )
        if resp.status_code == 400:
            raise RuntimeError("Requisição inválida rejeitada pelo endpoint LLM (HTTP 400).")
        if resp.status_code == 429 or resp.status_code >= 500:
            raise RuntimeError(f"HTTP {resp.status_code} no endpoint LLM.")
        resp.raise_for_status()

        escolhas = resp.json().get("choices", [])
        conteudo = escolhas[0].get("message", {}).get("content", "") if escolhas else ""
        if not conteudo:
            raise RuntimeError("Resposta vazia retornada pelo endpoint LLM.")
        return str(conteudo).rstrip("\n")

    def translate(self, text: str, src_lang: str, dest_lang: str) -> str:
        endpoint, headers, body = self._validar_e_montar_requisicao(text, src_lang, dest_lang)

        sonda_adquirida = self._disjuntor.verificar()
        concluido = False
        try:
            for tentativa in range(self._max_retries):
                try:
                    texto_traduzido = self._requisitar_llm(endpoint, headers, body)
                    self._disjuntor.registrar_sucesso()
                    concluido = True
                    return texto_traduzido
                except (ExcecaoAutenticacaoProvedor, ValueError):
                    raise
                except Exception as e:
                    if "HTTP 400" in str(e):
                        concluido = True
                        raise
                    msg = sanitizar_erro_http(str(e), segredos=[self._api_key])
                    if tentativa == self._max_retries - 1:
                        self._disjuntor.registrar_falha()
                        concluido = True
                        raise RuntimeError(f"Falha no endpoint LLM após {self._max_retries} tentativas: {msg}") from e
                    app_logger.warning(f"Endpoint LLM falhou. Retentando... Erro: {msg}")
                    time.sleep(DisjuntorRede.calcular_atraso_backoff(tentativa))
        finally:
            if sonda_adquirida and not concluido:
                self._disjuntor.liberar_sonda_interrompida()

        raise RuntimeError("Falha inesperada no fluxo de tradução OpenAI-compat.")
