"""Motor padrão de tradução via Google Translate sobre httpx moderno (sem googletrans/cgi)."""
from __future__ import annotations

import threading
import time

import httpx

from ..idiomas import Idiomas
from ..logger import app_logger
from .base import ExcecaoAutenticacaoProvedor, ExcecaoDisjuntorAberto, ITradutor
from .disjuntor import DisjuntorRede
from .env_config import sanitizar_erro_http

__all__ = ["ExcecaoDisjuntorAberto", "MotorTraducaoGoogle"]

_URL_GOOGLE_GTX = "https://translate.googleapis.com/translate_a/single"


class MotorTraducaoGoogle(ITradutor):
    """Adaptador síncrono para o endpoint gratuito do Google Translate usando httpx.Client."""

    def __init__(
        self,
        max_retries: int = 3,
        failure_threshold: int = 5,
        recovery_timeout: float = 60,
        transport: httpx.BaseTransport | None = None,
        timeout: httpx.Timeout | None = None,
    ):
        self._local = threading.local()
        self._max_retries = max(1, int(max_retries))
        self._transport = transport
        self._timeout = timeout or httpx.Timeout(15.0, connect=5.0)
        self._disjuntor = DisjuntorRede(
            failure_threshold=failure_threshold,
            recovery_timeout=recovery_timeout,
        )

    @property
    def identificador_cache(self) -> str:
        return "google"

    @property
    def _is_open(self) -> bool:
        return self._disjuntor._is_open

    @_is_open.setter
    def _is_open(self, valor: bool) -> None:
        self._disjuntor._is_open = bool(valor)

    @property
    def _failure_count(self) -> int:
        return self._disjuntor._failure_count

    @_failure_count.setter
    def _failure_count(self, valor: int) -> None:
        self._disjuntor._failure_count = int(valor)

    @property
    def _last_failure_time(self) -> float:
        return self._disjuntor._last_failure_time

    @_last_failure_time.setter
    def _last_failure_time(self, valor: float) -> None:
        self._disjuntor._last_failure_time = float(valor)

    @property
    def _sonda_half_open_ativa(self) -> bool:
        return self._disjuntor._sonda_half_open_ativa

    @_sonda_half_open_ativa.setter
    def _sonda_half_open_ativa(self, valor: bool) -> None:
        self._disjuntor._sonda_half_open_ativa = bool(valor)

    def _get_client(self) -> httpx.Client:
        """Retorna instância de httpx.Client isolada para a thread atual."""
        client = getattr(self._local, "client", None)
        if client is None:
            if self._transport is not None:
                client = httpx.Client(timeout=self._timeout, follow_redirects=True, transport=self._transport)
            else:
                client = httpx.Client(timeout=self._timeout, follow_redirects=True)
            self._local.client = client
        return client

    @property
    def _client(self) -> httpx.Client:
        """Propriedade que expõe o cliente HTTP isolado da thread atual."""
        return self._get_client()

    def _check_circuit(self) -> bool:
        return self._disjuntor.verificar()

    def _liberar_sonda_interrompida(self) -> None:
        self._disjuntor.liberar_sonda_interrompida()

    def _record_failure(self) -> None:
        self._disjuntor.registrar_falha()

    def _record_success(self) -> None:
        self._disjuntor.registrar_sucesso()

    @staticmethod
    def _extrair_texto_resposta(dados) -> str:
        """Extrai e concatena os segmentos traduzidos do payload JSON retornado pelo GTX."""
        if not isinstance(dados, list) or not dados or not isinstance(dados[0], list):
            raise RuntimeError("Resposta inválida retornada pela API do Google.")
        partes = [parte[0] for parte in dados[0] if isinstance(parte, list) and parte and parte[0]]
        texto = "".join(partes)
        if not texto:
            raise RuntimeError("Resposta vazia retornada pela API do Google.")
        return texto

    def translate(self, text: str, src_lang: str, dest_lang: str) -> str:
        dest_efetivo = Idiomas.normalizar_destino(dest_lang) or Idiomas.para_google(dest_lang)
        if not dest_efetivo or dest_efetivo == "auto":
            raise ValueError(f"Idioma de destino invalido para o Google Translate: '{dest_lang}'")
        dest_lang = dest_efetivo

        sonda_adquirida = self._check_circuit()
        concluido = False
        try:
            for tentativa in range(self._max_retries):
                try:
                    resposta = self._client.post(
                        _URL_GOOGLE_GTX,
                        params={
                            "client": "gtx",
                            "sl": src_lang,
                            "tl": dest_lang,
                            "dt": "t",
                        },
                        data={"q": text},
                        headers={"User-Agent": "Mozilla/5.0"},
                    )
                    if resposta.status_code in (401, 403):
                        concluido = True
                        raise ExcecaoAutenticacaoProvedor(
                            f"Acesso negado pela API do Google (HTTP {resposta.status_code})."
                        )
                    if resposta.status_code == 400:
                        self._record_failure()
                        concluido = True
                        raise RuntimeError("Requisição inválida rejeitada pela API do Google (HTTP 400).")
                    if resposta.status_code == 429 or resposta.status_code >= 500:
                        raise RuntimeError(f"HTTP {resposta.status_code} na API do Google.")
                    resposta.raise_for_status()

                    texto_traduzido = self._extrair_texto_resposta(resposta.json())
                    self._record_success()
                    concluido = True
                    return texto_traduzido

                except ExcecaoAutenticacaoProvedor:
                    raise
                except (TypeError, ValueError, AttributeError) as e:
                    self._record_failure()
                    concluido = True
                    msg = sanitizar_erro_http(str(e))
                    app_logger.error(f"Erro permanente na API do Google: {msg}")
                    raise RuntimeError(f"Erro permanente na API do Google: {msg}") from e
                except Exception as e:
                    if concluido:
                        raise
                    msg = sanitizar_erro_http(str(e))
                    if tentativa == self._max_retries - 1:
                        self._record_failure()
                        concluido = True
                        raise RuntimeError(f"Falha no Google após {self._max_retries} tentativas: {msg}") from e

                    app_logger.warning(f"Google API falhou. Retentando em breve... Erro: {msg}")
                    time.sleep(DisjuntorRede.calcular_atraso_backoff(tentativa))
        finally:
            if sonda_adquirida and not concluido:
                self._liberar_sonda_interrompida()

        raise RuntimeError("Falha inesperada no fluxo de tradução do Google.")
