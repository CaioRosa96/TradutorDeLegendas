"""Contratos e exceções base para motores de tradução plugáveis."""
from abc import ABC, abstractmethod


class ExcecaoDisjuntorAberto(Exception):
    """Exceção lançada quando o Circuit Breaker está aberto para evitar banimento de IP."""


class ExcecaoAutenticacaoProvedor(RuntimeError):
    """Exceção lançada quando credenciais ou permissões HTTP (401/403) são inválidas."""


class ITradutor(ABC):
    """Interface abstrata (Contrato) para todos os motores de tradução.

    Qualquer provedor (Google, DeepL, Gemini, OpenAI-compatível) deve implementar
    este contrato, isolando a aplicação principal de APIs e SDKs externos.
    """

    @property
    def identificador_cache(self) -> str:
        """Identificador único do provedor/modelo para particionamento do cache SQLite."""
        return "google"

    @abstractmethod
    def translate(self, text: str, src_lang: str, dest_lang: str) -> str:
        """Recebe um texto puro (ou bloco com quebras de linha) e retorna a tradução."""
        pass
