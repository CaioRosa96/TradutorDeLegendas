"""Fachada estática de compatibilidade para operações de inspeção, extração e multiplexação."""
from __future__ import annotations

from .config import GerenciadorConfig
from .midia import (
    detectar_formato,
    detectar_formato_audio,
    embutir_legenda as _embutir_legenda,
    extrair_audio as _extrair_audio,
    extrair_legenda as _extrair_legenda,
    extrair_trilha as _extrair_trilha,
    identificar_mkvs_sem_legenda,
    listar_idiomas_legendas,
    listar_trilhas,
    resolver_indice_legenda_ffmpeg,
    selecionar_trilha,
    selecionar_trilha_audio,
)


class ManipuladorMkv:
    """Fachada estática que delega operações de mídia para os módulos de tradutor.midia."""

    @staticmethod
    def _detectar_formato(codec, codec_id):
        """Retorna a extensão do formato de legenda ou None se não for suportado."""
        return detectar_formato(codec, codec_id)

    @staticmethod
    def _detectar_formato_audio(codec, codec_id):
        """Retorna a extensão de áudio correspondente ao codec da trilha."""
        return detectar_formato_audio(codec, codec_id)

    @staticmethod
    def _localizar_ffmpeg():
        """Localiza um binário ffmpeg configurado pelo usuário, portátil ou no PATH do sistema."""
        return GerenciadorConfig.get_ffmpeg_path()

    @staticmethod
    def listar_trilhas(caminho_arquivo: str):
        """Inspeciona o contêiner multimídia via mkvmerge -J e retorna as trilhas encontradas."""
        return listar_trilhas(caminho_arquivo)

    @staticmethod
    def _resolver_indice_legenda_ffmpeg(caminho_arquivo: str, track_id: int) -> int | None:
        """Calcula o índice ordinal da legenda entre as trilhas de legenda para -map 0:s:<idx>."""
        return resolver_indice_legenda_ffmpeg(
            caminho_arquivo,
            track_id,
            listar_trilhas_fn=ManipuladorMkv.listar_trilhas,
        )

    @staticmethod
    def extrair_trilha(
        caminho_mkv: str,
        track_id: int,
        caminho_destino: str,
        indice_legenda: int | None = None,
    ) -> str:
        """Extrai uma trilha específica (.ass, .srt ou áudio) via mkvextract ou ffmpeg."""
        return _extrair_trilha(
            caminho_mkv,
            track_id,
            caminho_destino,
            indice_legenda=indice_legenda,
            localizar_ffmpeg=ManipuladorMkv._localizar_ffmpeg,
            listar_trilhas_fn=ManipuladorMkv.listar_trilhas,
        )

    @staticmethod
    def listar_idiomas_legendas(caminhos_mkv):
        """Retorna uma lista de idiomas únicos encontrados nos vídeos fornecidos."""
        return listar_idiomas_legendas(caminhos_mkv)

    @staticmethod
    def identificar_mkvs_sem_legenda(caminhos_mkv: list) -> set:
        """Retorna o conjunto de caminhos MKV sem trilha de legenda compatível (.ass ou .srt)."""
        return identificar_mkvs_sem_legenda(caminhos_mkv)

    @staticmethod
    def extrair_legenda(caminho_mkv, pasta_destino, idioma_preferido, logger):
        """Extrai a trilha de legenda preferida de um arquivo MKV."""
        return _extrair_legenda(
            caminho_mkv,
            pasta_destino,
            idioma_preferido,
            logger,
            extrair_trilha_fn=ManipuladorMkv.extrair_trilha,
        )

    @staticmethod
    def extrair_audio(caminho_mkv, pasta_destino, idioma_preferido, logger):
        """Extrai a trilha de áudio preferida do MKV para transcrição."""
        return _extrair_audio(
            caminho_mkv,
            pasta_destino,
            idioma_preferido,
            logger,
            localizar_ffmpeg=ManipuladorMkv._localizar_ffmpeg,
        )

    @staticmethod
    def _selecionar_trilha(info, idioma_preferido):
        """Seleciona a melhor trilha de legenda do MKV com base no idioma preferido."""
        return selecionar_trilha(info, idioma_preferido)

    @staticmethod
    def _selecionar_trilha_audio(info, idioma_preferido):
        """Seleciona a trilha de áudio do MKV priorizando o idioma solicitado."""
        return selecionar_trilha_audio(info, idioma_preferido)

    @staticmethod
    def embutir_legenda(caminho_mkv_original, caminho_legenda_traduzida, caminho_saida, idioma_destino, logger):
        """Embute a legenda traduzida no contêiner (.mkv via mkvmerge/ffmpeg, .mp4/.webm via ffmpeg)."""
        return _embutir_legenda(
            caminho_mkv_original,
            caminho_legenda_traduzida,
            caminho_saida,
            idioma_destino,
            logger,
            localizar_ffmpeg=ManipuladorMkv._localizar_ffmpeg,
        )
