"""Submódulos especializados das abas do ModalConfiguracoes."""

from .aba_geral import AbaGeralConfig
from .aba_sistema import AbaSistemaConfig
from .aba_sobre import AbaSobreConfig
from .componentes import FabricaComponentesConfig

__all__ = [
    "FabricaComponentesConfig",
    "AbaGeralConfig",
    "AbaSistemaConfig",
    "AbaSobreConfig",
]
