"""Fábrica de instanciação de motores de tradução plugáveis sobre ITradutor."""
from __future__ import annotations

from .base import ITradutor
from .deepl import MotorTraducaoDeepL
from .gemini import MotorTraducaoGemini
from .google import MotorTraducaoGoogle
from .openai_compat import MotorTraducaoOpenAICompat


class FabricaTradutores:
    """Seleciona e instancia o adaptador de tradução adequado ao provedor configurado."""

    PROVEDORES_SUPORTADOS = ("google", "deepl", "gemini", "openai_compat")

    @classmethod
    def listar_provedores_disponiveis(cls) -> list[str]:
        """Retorna a lista ordenada dos provedores suportados pela aplicação."""
        return list(cls.PROVEDORES_SUPORTADOS)

    @classmethod
    def criar(
        cls,
        provedor: str = "google",
        modelo: str = "",
        max_retries: int = 3,
        **kwargs,
    ) -> ITradutor:
        """Instancia o motor correspondente ao identificador de provedor informado."""
        chave = (provedor or "google").strip().lower()
        if chave == "google":
            return MotorTraducaoGoogle(max_retries=max_retries, **kwargs)
        if chave == "deepl":
            return MotorTraducaoDeepL(max_retries=max_retries, **kwargs)
        if chave == "gemini":
            return MotorTraducaoGemini(modelo=modelo, max_retries=max_retries, **kwargs)
        if chave == "openai_compat":
            return MotorTraducaoOpenAICompat(modelo=modelo, max_retries=max_retries, **kwargs)

        suportados = ", ".join(cls.PROVEDORES_SUPORTADOS)
        raise ValueError(f"Provedor de tradução desconhecido: '{provedor}'. Suportados: {suportados}")
