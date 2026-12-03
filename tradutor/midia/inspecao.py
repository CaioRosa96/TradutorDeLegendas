"""Inspeção, detecção de codecs e seleção de trilhas em contêineres multimídia."""
from __future__ import annotations

import json
import os
import subprocess

from ..config import GerenciadorConfig

FORMATOS_LEGENDA = {
    ".ass": ["ass", "substation", "s_text/ass"],
    ".srt": ["srt", "s_text/utf8", "subrip", "mov_text", "tx3g", "webvtt", "wvtt", "s_text/webvtt"],
}

FORMATOS_AUDIO = {
    ".wav": ["pcm", "a_pcm"],
    ".flac": ["flac", "a_flac"],
    ".mp3": ["mp3", "mpeg/l3", "a_mpeg/l3"],
    ".ogg": ["vorbis", "a_vorbis"],
    ".opus": ["opus", "a_opus"],
    ".aac": ["aac", "a_aac"],
    ".ac3": ["ac3", "eac3", "a_ac3", "a_eac3"],
}

EXTENSOES_SEM_PROBE_MKV = (".mp4", ".webm", ".avi", ".wmv")


def detectar_formato(codec: str, codec_id: str) -> str | None:
    """Retorna a extensão do formato de legenda ou None se não for suportado."""
    texto_busca = f"{codec} {codec_id}".lower()
    for ext, palavras_chave in FORMATOS_LEGENDA.items():
        if any(palavra in texto_busca for palavra in palavras_chave):
            return ext
    return None


def detectar_formato_audio(codec: str, codec_id: str) -> str:
    """Retorna a extensão de áudio correspondente ao codec da trilha."""
    texto_busca = f"{codec} {codec_id}".lower()
    for ext, palavras_chave in FORMATOS_AUDIO.items():
        if any(palavra in texto_busca for palavra in palavras_chave):
            return ext
    return ".mka"


def inspecionar_container(caminho_arquivo: str) -> dict:
    """Executa mkvmerge -J no arquivo e retorna o JSON decodificado."""
    mkvmerge, _ = GerenciadorConfig.get_mkv_bins()
    resultado = subprocess.run(
        [mkvmerge, "-J", caminho_arquivo],
        capture_output=True,
        text=True,
        check=True,
        encoding="utf-8",
        errors="ignore",
        creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0,
    )
    return json.loads(resultado.stdout)


def listar_trilhas(caminho_arquivo: str) -> list:
    """Inspeciona o contêiner multimídia via mkvmerge -J e retorna as trilhas encontradas."""
    if not GerenciadorConfig.check_dependencies():
        return []

    try:
        info = inspecionar_container(caminho_arquivo)
    except Exception:
        return []

    from ..manipulador_midia import TrilhaMidia

    trilhas = []
    for track in info.get("tracks", []):
        t_id = track.get("id", 0)
        t_type = track.get("type", "")
        codec = track.get("codec", "")
        props = track.get("properties", {})
        codec_id = props.get("codec_id", "")
        lang = props.get("language", "und") or "und"
        name = props.get("track_name", "")
        formato = ""
        if t_type == "subtitles":
            formato = detectar_formato(codec.lower(), codec_id.lower()) or ""
        elif t_type == "audio":
            formato = detectar_formato_audio(codec.lower(), codec_id.lower()) or ""

        trilhas.append(
            TrilhaMidia(
                id=t_id,
                tipo=t_type,
                idioma=lang.lower(),
                codec=codec,
                formato=formato,
                nome=name,
            )
        )
    return trilhas


def resolver_indice_legenda_ffmpeg(
    caminho_arquivo: str,
    track_id: int,
    *,
    listar_trilhas_fn=None,
) -> int | None:
    """Calcula o índice ordinal da legenda entre as trilhas de legenda para -map 0:s:<idx>."""
    obter_trilhas = listar_trilhas_fn or listar_trilhas
    trilhas = obter_trilhas(caminho_arquivo)
    trilhas_legenda = [t for t in trilhas if t.tipo == "subtitles"]
    for sub_idx, trilha in enumerate(trilhas_legenda):
        if trilha.id == track_id:
            return sub_idx
    return None


def listar_idiomas_legendas(caminhos_mkv: list[str]) -> list[str]:
    """Retorna uma lista ordenada de idiomas únicos encontrados nos vídeos fornecidos."""
    if not GerenciadorConfig.check_dependencies():
        return []

    idiomas: set[str] = set()
    for mkv in caminhos_mkv:
        try:
            info = inspecionar_container(mkv)
            encontrou_legenda = False
            idiomas_audio: set[str] = set()
            for track in info.get("tracks", []):
                props = track.get("properties", {})
                lang = props.get("language", "und").lower()
                if track.get("type") == "subtitles":
                    codec = track.get("codec", "").lower()
                    codec_id = props.get("codec_id", "").lower()
                    if detectar_formato(codec, codec_id):
                        idiomas.add(lang)
                        encontrou_legenda = True
                elif track.get("type") == "audio":
                    idiomas_audio.add(lang)
            if not encontrou_legenda:
                idiomas.update(idiomas_audio)
        except Exception:
            continue

    return sorted(idiomas)


def identificar_mkvs_sem_legenda(caminhos_mkv: list[str]) -> set[str]:
    """Retorna o conjunto de vídeos que não possuem trilha de legenda compatível (.ass ou .srt)."""
    if not GerenciadorConfig.check_dependencies():
        return set()

    sem_legenda: set[str] = set()
    for mkv in caminhos_mkv:
        try:
            info = inspecionar_container(mkv)
            tem_legenda = any(
                track.get("type") == "subtitles"
                and detectar_formato(
                    track.get("codec", "").lower(),
                    track.get("properties", {}).get("codec_id", "").lower(),
                )
                for track in info.get("tracks", [])
            )
            if not tem_legenda:
                sem_legenda.add(mkv)
        except Exception:
            if mkv.lower().endswith(EXTENSOES_SEM_PROBE_MKV):
                sem_legenda.add(mkv)
            continue

    return sem_legenda


def selecionar_trilha(info: dict, idioma_preferido: str | None):
    """Seleciona a melhor trilha de legenda do contêiner com base no idioma preferido."""
    track_id = None
    fallback_track_id = None
    selected_ext = ".ass"
    fallback_ext = ".ass"
    selected_lang = "und"
    fallback_lang = "und"

    for track in info.get("tracks", []):
        if track.get("type") != "subtitles":
            continue

        codec = track.get("codec", "").lower()
        props = track.get("properties", {})
        codec_id = props.get("codec_id", "").lower()
        lang = props.get("language", "und").lower() or "und"

        ext = detectar_formato(codec, codec_id)
        if ext is None:
            continue

        if fallback_track_id is None:
            fallback_track_id = track["id"]
            fallback_ext = ext
            fallback_lang = lang

        if idioma_preferido and lang == idioma_preferido.lower():
            track_id = track["id"]
            selected_ext = ext
            selected_lang = lang
            break

    if track_id is None:
        return fallback_track_id, fallback_ext, fallback_lang
    return track_id, selected_ext, selected_lang


def selecionar_trilha_audio(info: dict, idioma_preferido: str | None):
    """Seleciona a trilha de áudio do contêiner priorizando o idioma solicitado."""
    track_id = None
    fallback_track_id = None
    selected_ext = ".mka"
    fallback_ext = ".mka"
    selected_lang = "und"
    fallback_lang = "und"

    for track in info.get("tracks", []):
        if track.get("type") != "audio":
            continue

        codec = track.get("codec", "").lower()
        props = track.get("properties", {})
        codec_id = props.get("codec_id", "").lower()
        lang = props.get("language", "und").lower() or "und"
        ext = detectar_formato_audio(codec, codec_id)

        if fallback_track_id is None:
            fallback_track_id = track["id"]
            fallback_ext = ext
            fallback_lang = lang

        if idioma_preferido and lang == idioma_preferido.lower():
            track_id = track["id"]
            selected_ext = ext
            selected_lang = lang
            break

    if track_id is None:
        return fallback_track_id, fallback_ext, fallback_lang
    return track_id, selected_ext, selected_lang
