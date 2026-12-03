"""Disjuntor de rede (Circuit Breaker) thread-safe reutilizável entre motores."""
from __future__ import annotations

import random
import threading
import time

from ..logger import app_logger
from .base import ExcecaoDisjuntorAberto


class DisjuntorRede:
    """Controla falhas consecutivas e bloqueia rajadas contra APIs externas."""

    def __init__(self, failure_threshold: int = 5, recovery_timeout: float = 60):
        self._lock = threading.Lock()
        self._failure_count = 0
        self._failure_threshold = failure_threshold
        self._last_failure_time = 0.0
        self._recovery_timeout = recovery_timeout
        self._is_open = False
        self._sonda_half_open_ativa = False

    def verificar(self) -> bool:
        """Valida se a requisição pode prosseguir ou adquire a sonda única em Half-Open."""
        deve_logar_half_open = False
        with self._lock:
            if self._is_open:
                if time.time() - self._last_failure_time > self._recovery_timeout:
                    if self._sonda_half_open_ativa:
                        raise ExcecaoDisjuntorAberto("Circuit Breaker HALF-OPEN: Sonda em andamento.")
                    self._is_open = False
                    self._sonda_half_open_ativa = True
                    deve_logar_half_open = True
                else:
                    raise ExcecaoDisjuntorAberto("Circuit Breaker ABERTO: Abortando para evitar banimentos.")
            elif self._sonda_half_open_ativa:
                raise ExcecaoDisjuntorAberto("Circuit Breaker HALF-OPEN: Sonda em andamento.")
        if deve_logar_half_open:
            app_logger.info("Circuit Breaker: Testando recuperação da API (Half-Open).")
        return deve_logar_half_open

    def liberar_sonda_interrompida(self) -> None:
        """Libera a trava de sonda Half-Open quando ocorre exceção imprevista no chamador."""
        with self._lock:
            if self._sonda_half_open_ativa:
                self._sonda_half_open_ativa = False
                self._is_open = True
                self._last_failure_time = time.time()

    def registrar_falha(self) -> None:
        """Incrementa contador de falhas e abre o disjuntor ao atingir o limiar."""
        deve_logar_erro = False
        with self._lock:
            self._sonda_half_open_ativa = False
            self._failure_count += 1
            self._last_failure_time = time.time()
            if self._failure_count >= self._failure_threshold:
                self._is_open = True
                deve_logar_erro = True
        if deve_logar_erro:
            app_logger.error(f"Circuit Breaker disparado! Atingiu {self._failure_threshold} falhas seguidas.")

    def registrar_sucesso(self) -> None:
        """Reseta falhas acumuladas e fecha o disjuntor após resposta bem-sucedida."""
        deve_logar_recuperacao = False
        with self._lock:
            if self._failure_count > 0 or self._sonda_half_open_ativa:
                deve_logar_recuperacao = True
            self._failure_count = 0
            self._is_open = False
            self._sonda_half_open_ativa = False
        if deve_logar_recuperacao:
            app_logger.info("Circuit Breaker: Conexão estabilizada. Resetando falhas.")

    @staticmethod
    def calcular_atraso_backoff(tentativa: int) -> float:
        """Retorna atraso exponencial com jitter aleatório para evitar thundering herd."""
        return (2 ** tentativa) + random.uniform(0.0, 0.5)
