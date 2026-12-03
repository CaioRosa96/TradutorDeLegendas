"""Pacote de motores plugáveis de tradução sob o contrato ITradutor."""

from .base import ExcecaoAutenticacaoProvedor, ExcecaoDisjuntorAberto, ITradutor
from .deepl import MotorTraducaoDeepL
from .disjuntor import DisjuntorRede
from .fabrica import FabricaTradutores
from .gemini import MotorTraducaoGemini
from .google import MotorTraducaoGoogle
from .openai_compat import MotorTraducaoOpenAICompat

__all__ = [
    "ITradutor",
    "ExcecaoDisjuntorAberto",
    "ExcecaoAutenticacaoProvedor",
    "DisjuntorRede",
    "MotorTraducaoGoogle",
    "MotorTraducaoDeepL",
    "MotorTraducaoGemini",
    "MotorTraducaoOpenAICompat",
    "FabricaTradutores",
]
