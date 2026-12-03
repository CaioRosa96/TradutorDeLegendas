"""Módulos especializados de inspeção, extração e multiplexação de mídia."""

from .extracao import extrair_audio, extrair_legenda, extrair_trilha
from .inspecao import (
    detectar_formato,
    detectar_formato_audio,
    identificar_mkvs_sem_legenda,
    inspecionar_container,
    listar_idiomas_legendas,
    listar_trilhas,
    resolver_indice_legenda_ffmpeg,
    selecionar_trilha,
    selecionar_trilha_audio,
)
from .multiplexacao import embutir_legenda

__all__ = [
    "detectar_formato",
    "detectar_formato_audio",
    "inspecionar_container",
    "listar_trilhas",
    "resolver_indice_legenda_ffmpeg",
    "listar_idiomas_legendas",
    "identificar_mkvs_sem_legenda",
    "selecionar_trilha",
    "selecionar_trilha_audio",
    "extrair_trilha",
    "extrair_legenda",
    "extrair_audio",
    "embutir_legenda",
]
