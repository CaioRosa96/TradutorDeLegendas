"""Adaptador de tradução para a API REST da DeepL sobre httpx."""
from __future__ import annotations

import threading
import time

import httpx

from ..idiomas import Idiomas
from ..logger import app_logger
from .base import ExcecaoAutenticacaoProvedor, ITradutor
from .disjuntor import DisjuntorRede
from .env_config import obter_variavel_ambiente, sanitizar_erro_http

_MAPA_DESTINO_DEEPL = {
    "pt": "PT-BR",
    "pt-br": "PT-BR",
    "en": "EN-US",
    "zh-cn": "ZH-HANS",
    "zh-tw": "ZH-HANT",
}


class MotorTraducaoDeepL(ITradutor):
    """Implementação do contrato ITradutor usando a API v2 da DeepL (Free ou Pro)."""

    def __init__(
        self,
        api_key: str | None = None,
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
            else obter_variavel_ambiente("TDL_DEEPL_API_KEY", "", caminho_env)
        )
        self._max_retries = max(1, int(max_retries))
        self._transport = transport
        self._timeout = timeout or httpx.Timeout(20.0, connect=5.0)
        self._disjuntor = DisjuntorRede(
            failure_threshold=failure_threshold,
            recovery_timeout=recovery_timeout,
        )

    @property
    def identificador_cache(self) -> str:
        return "deepl"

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
    def _resolver_endpoint(api_key: str) -> str:
        dominio = "api-free.deepl.com" if api_key.endswith(":fx") else "api.deepl.com"
        return f"https://{dominio}/v2/translate"

    @staticmethod
    def _mapear_destino(dest_lang: str) -> str:
        dest_norm = Idiomas.normalizar_destino(dest_lang) or Idiomas.para_google(dest_lang)
        if not dest_norm or dest_norm == "auto":
            raise ValueError(f"Idioma de destino inválido para DeepL: '{dest_lang}'")
        return _MAPA_DESTINO_DEEPL.get(dest_norm.lower(), dest_norm.upper())

    def _requisitar_deepl(self, endpoint: str, payload: dict[str, object]) -> tuple[str, bool]:
        """Executa uma requisição HTTP ao endpoint DeepL e extrai o texto traduzido."""
        resp = self._get_client().post(
            endpoint,
            headers={"Authorization": f"DeepL-Auth-Key {self._api_key}"},
            json=payload,
        )
        if resp.status_code in (401, 403):
            raise ExcecaoAutenticacaoProvedor(
                f"Credencial DeepL rejeitada (HTTP {resp.status_code})."
            )
        if resp.status_code in (400, 456):
            return self._erro_permanente_deepl(resp.status_code)
        if resp.status_code == 429 or resp.status_code >= 500:
            raise RuntimeError(f"HTTP {resp.status_code} na API DeepL.")
        resp.raise_for_status()

        traducoes = resp.json().get("translations", [])
        if not traducoes or not isinstance(traducoes[0], dict) or "text" not in traducoes[0]:
            raise RuntimeError("Resposta inválida retornada pela API DeepL.")
        return str(traducoes[0]["text"]), True

    @staticmethod
    def _erro_permanente_deepl(status_code: int) -> tuple[str, bool]:
        raise RuntimeError(f"Erro permanente na API DeepL (HTTP {status_code}).")

    def translate(self, text: str, src_lang: str, dest_lang: str) -> str:
        if not self._api_key:
            raise ExcecaoAutenticacaoProvedor("Variável TDL_DEEPL_API_KEY ausente para o provedor DeepL.")

        target_lang = self._mapear_destino(dest_lang)
        source_norm = Idiomas.para_google(src_lang) if src_lang else "auto"
        endpoint = self._resolver_endpoint(self._api_key)

        payload: dict[str, object] = {"text": [text], "target_lang": target_lang}
        if source_norm and source_norm != "auto":
            payload["source_lang"] = source_norm.split("-")[0].upper()

        sonda_adquirida = self._disjuntor.verificar()
        concluido = False
        try:
            for tentativa in range(self._max_retries):
                try:
                    texto_traduzido, _ = self._requisitar_deepl(endpoint, payload)
                    self._disjuntor.registrar_sucesso()
                    concluido = True
                    return texto_traduzido
                except (ExcecaoAutenticacaoProvedor, ValueError):
                    raise
                except Exception as e:
                    if "Erro permanente na API DeepL" in str(e):
                        concluido = True
                        raise
                    msg = sanitizar_erro_http(str(e), segredos=[self._api_key])
                    if tentativa == self._max_retries - 1:
                        self._disjuntor.registrar_falha()
                        concluido = True
                        raise RuntimeError(f"Falha no DeepL após {self._max_retries} tentativas: {msg}") from e
                    app_logger.warning(f"DeepL falhou. Retentando... Erro: {msg}")
                    time.sleep(DisjuntorRede.calcular_atraso_backoff(tentativa))
        finally:
            if sonda_adquirida and not concluido:
                self._disjuntor.liberar_sonda_interrompida()

        raise RuntimeError("Falha inesperada no fluxo de tradução do DeepL.")
