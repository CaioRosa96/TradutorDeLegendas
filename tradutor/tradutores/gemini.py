"""Adaptador de tradução para a API Gemini (generativelanguage) sobre httpx."""
from __future__ import annotations

import threading
import time

import httpx

from ..idiomas import Idiomas
from ..logger import app_logger
from .base import ExcecaoAutenticacaoProvedor, ITradutor
from .disjuntor import DisjuntorRede
from .env_config import obter_variavel_ambiente, sanitizar_erro_http

_MODELO_GEMINI_PADRAO = "gemini-2.5-flash"


class MotorTraducaoGemini(ITradutor):
    """Implementação do contrato ITradutor consumindo a API REST do Google Gemini."""

    def __init__(
        self,
        api_key: str | None = None,
        modelo: str = "",
        max_retries: int = 3,
        failure_threshold: int = 5,
        recovery_timeout: float = 60,
        transport: httpx.BaseTransport | None = None,
        timeout: httpx.Timeout | None = None,
        caminho_env: str | None = None,
    ):
        self._local = threading.local()
        self._api_key = (
            api_key.strip()
            if api_key is not None
            else obter_variavel_ambiente("TDL_GEMINI_API_KEY", "", caminho_env)
        )
        modelo_cfg = modelo or obter_variavel_ambiente("TDL_GEMINI_MODEL", _MODELO_GEMINI_PADRAO, caminho_env)
        self._modelo = modelo_cfg.strip() or _MODELO_GEMINI_PADRAO
        self._max_retries = max(1, int(max_retries))
        self._transport = transport
        self._timeout = timeout or httpx.Timeout(30.0, connect=5.0)
        self._disjuntor = DisjuntorRede(
            failure_threshold=failure_threshold,
            recovery_timeout=recovery_timeout,
        )

    @property
    def identificador_cache(self) -> str:
        return f"gemini:{self._modelo}"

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

    @staticmethod
    def _extrair_texto(dados: dict) -> str:
        candidatos = dados.get("candidates", [])
        if not candidatos:
            raise RuntimeError("Resposta vazia retornada pela API Gemini.")
        partes = candidatos[0].get("content", {}).get("parts", [])
        texto = "".join(p.get("text", "") for p in partes if isinstance(p, dict))
        if not texto:
            raise RuntimeError("Conteúdo de texto ausente na resposta da API Gemini.")
        return texto.rstrip("\n")

    def translate(self, text: str, src_lang: str, dest_lang: str) -> str:
        if not self._api_key:
            raise ExcecaoAutenticacaoProvedor("Variável TDL_GEMINI_API_KEY ausente para o provedor Gemini.")

        dest_norm = Idiomas.normalizar_destino(dest_lang) or Idiomas.para_google(dest_lang)
        if not dest_norm or dest_norm == "auto":
            raise ValueError(f"Idioma de destino inválido para Gemini: '{dest_lang}'")

        endpoint = (
            f"https://generativelanguage.googleapis.com/v1beta/models/"
            f"{self._modelo}:generateContent"
        )
        body = {
            "systemInstruction": {"parts": [{"text": self._construir_instrucao(src_lang, dest_norm)}]},
            "contents": [{"role": "user", "parts": [{"text": text}]}],
            "generationConfig": {"temperature": 0.1},
        }

        sonda_adquirida = self._disjuntor.verificar()
        concluido = False
        try:
            for tentativa in range(self._max_retries):
                try:
                    resp = self._get_client().post(
                        endpoint,
                        headers={
                            "x-goog-api-key": self._api_key,
                            "Content-Type": "application/json",
                        },
                        json=body,
                    )
                    if resp.status_code in (401, 403):
                        concluido = True
                        raise ExcecaoAutenticacaoProvedor(
                            f"Credencial Gemini rejeitada (HTTP {resp.status_code})."
                        )
                    if resp.status_code == 400:
                        concluido = True
                        raise RuntimeError("Requisição inválida rejeitada pela API Gemini (HTTP 400).")
                    if resp.status_code == 429 or resp.status_code >= 500:
                        raise RuntimeError(f"HTTP {resp.status_code} na API Gemini.")
                    resp.raise_for_status()

                    texto_traduzido = self._extrair_texto(resp.json())
                    self._disjuntor.registrar_sucesso()
                    concluido = True
                    return texto_traduzido
                except (ExcecaoAutenticacaoProvedor, ValueError):
                    raise
                except Exception as e:
                    if concluido:
                        raise
                    msg = sanitizar_erro_http(str(e), segredos=[self._api_key])
                    if tentativa == self._max_retries - 1:
                        self._disjuntor.registrar_falha()
                        concluido = True
                        raise RuntimeError(f"Falha no Gemini após {self._max_retries} tentativas: {msg}") from e
                    app_logger.warning(f"Gemini falhou. Retentando... Erro: {msg}")
                    time.sleep(DisjuntorRede.calcular_atraso_backoff(tentativa))
        finally:
            if sonda_adquirida and not concluido:
                self._disjuntor.liberar_sonda_interrompida()

        raise RuntimeError("Falha inesperada no fluxo de tradução do Gemini.")
