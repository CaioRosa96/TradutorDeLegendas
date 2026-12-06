"""Extração de trilhas de legenda e áudio via MKVToolNix e FFmpeg."""
from __future__ import annotations

import os
import subprocess

from ..config import GerenciadorConfig
from .inspecao import (
    inspecionar_container,
    resolver_indice_legenda_ffmpeg,
    selecionar_trilha,
    selecionar_trilha_audio,
)


def extrair_trilha(
    caminho_mkv: str,
    track_id: int,
    caminho_destino: str,
    indice_legenda: int | None = None,
    *,
    localizar_ffmpeg=None,
    listar_trilhas_fn=None,
) -> str:
    """Extrai uma trilha específica (.ass, .srt ou áudio) via mkvextract ou ffmpeg."""
    flags = subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0
    if not caminho_mkv.lower().endswith(".mkv"):
        obter_ffmpeg = localizar_ffmpeg or GerenciadorConfig.get_ffmpeg_path
        ffmpeg_bin = obter_ffmpeg()
        if ffmpeg_bin:
            sub_idx = (
                indice_legenda
                if indice_legenda is not None
                else resolver_indice_legenda_ffmpeg(
                    caminho_mkv, track_id, listar_trilhas_fn=listar_trilhas_fn
                )
            )
            mapas = [f"0:s:{sub_idx}", f"0:{track_id}"] if sub_idx is not None else [f"0:{track_id}"]
            for mapa in mapas:
                cmd_ff = [ffmpeg_bin, "-y", "-i", caminho_mkv, "-map", mapa, caminho_destino]
                res_ff = subprocess.run(
                    cmd_ff,
                    check=False,
                    capture_output=True,
                    text=True,
                    encoding="utf-8",
                    errors="ignore",
                    creationflags=flags,
                )
                if res_ff.returncode == 0:
                    return caminho_destino
            raise ValueError("Nenhuma legenda compatível pôde ser extraída deste vídeo.")

    _, mkvextract = GerenciadorConfig.get_mkv_bins()
    comando_extrair = [mkvextract, "tracks", caminho_mkv, f"{track_id}:{caminho_destino}"]
    resultado_extrair = subprocess.run(
        comando_extrair,
        check=False,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="ignore",
        creationflags=flags,
    )
    if resultado_extrair.returncode not in (0, 1):
        erro_msg = resultado_extrair.stderr.strip() or f"Código de saída {resultado_extrair.returncode}"
        raise RuntimeError(f"Erro ao extrair trilha do MKV: {erro_msg}")
    return caminho_destino


def extrair_legenda(
    caminho_mkv: str,
    pasta_destino: str,
    idioma_preferido: str | None,
    logger,
    *,
    extrair_trilha_fn=None,
) -> tuple[str, str]:
    """Extrai a trilha de legenda preferida de um arquivo de vídeo."""
    logger("Analisando estrutura do vídeo MKV...")
    try:
        info = inspecionar_container(caminho_mkv)
    except Exception as e:
        if not caminho_mkv.lower().endswith(".mkv"):
            raise ValueError("Nenhuma legenda (.ass ou .srt) encontrada neste vídeo.") from e
        raise RuntimeError(f"Erro ao ler MKV (Verifique dependências): {e}") from e

    track_id, selected_ext, idioma_real = selecionar_trilha(info, idioma_preferido)
    if track_id is None:
        raise ValueError("Nenhuma legenda (.ass ou .srt) encontrada neste MKV.")

    pref = (idioma_preferido or "").strip().lower()
    if pref and pref != "auto" and pref != idioma_real:
        logger(f"[AVISO] Idioma '{pref}' ausente neste vídeo; usando a faixa '{idioma_real}'.")

    nome_base = os.path.basename(caminho_mkv).rsplit(".", 1)[0]
    caminho_extraido = os.path.join(pasta_destino, f"{nome_base}_ORIGINAL{selected_ext}")

    logger("Extraindo trilha original para processamento...")
    fn_extrair = extrair_trilha_fn or extrair_trilha
    if caminho_mkv.lower().endswith(".mkv"):
        fn_extrair(caminho_mkv, track_id, caminho_extraido)
    else:
        trilhas_sub_ids = [t.get("id") for t in info.get("tracks", []) if t.get("type") == "subtitles"]
        sub_idx = trilhas_sub_ids.index(track_id) if track_id in trilhas_sub_ids else None
        fn_extrair(caminho_mkv, track_id, caminho_extraido, indice_legenda=sub_idx)
    return caminho_extraido, idioma_real


def extrair_audio(
    caminho_mkv: str,
    pasta_destino: str,
    idioma_preferido: str | None,
    logger,
    *,
    localizar_ffmpeg=None,
) -> tuple[str, str]:
    """Extrai a trilha de áudio preferida para transcrição (preferindo WAV 16 kHz mono)."""
    _, mkvextract = GerenciadorConfig.get_mkv_bins()
    flags = subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0
    logger("Analisando trilhas de áudio do vídeo MKV...")

    info = None
    try:
        info = inspecionar_container(caminho_mkv)
    except Exception as e:
        if caminho_mkv.lower().endswith(".mkv"):
            raise RuntimeError(f"Erro ao ler MKV (Verifique dependências): {e}") from e

    if info is not None:
        track_id, selected_ext, idioma_real = selecionar_trilha_audio(info, idioma_preferido)
        if track_id is None:
            raise ValueError("Nenhuma trilha de áudio encontrada neste MKV.")
        mapa_audio = f"0:{track_id}"
    else:
        track_id = 0
        selected_ext = ".wav"
        pref_limpo = (idioma_preferido or "").strip().lower()
        idioma_real = pref_limpo if pref_limpo and pref_limpo != "auto" else "und"
        mapa_audio = "0:a:0"

    pref = (idioma_preferido or "").strip().lower()
    if pref and pref != "auto" and pref != idioma_real:
        logger(f"[AVISO] Idioma de áudio '{pref}' ausente neste vídeo; usando a faixa '{idioma_real}'.")

    nome_base = os.path.basename(caminho_mkv).rsplit(".", 1)[0]
    obter_ffmpeg = localizar_ffmpeg or GerenciadorConfig.get_ffmpeg_path
    ffmpeg_bin = obter_ffmpeg()

    if ffmpeg_bin:
        caminho_extraido = os.path.join(pasta_destino, f"{nome_base}_ORIGINAL_AUDIO.wav")
        logger("Extraindo e convertendo áudio para WAV 16 kHz mono (FFmpeg)...")
        comando_ffmpeg = [
            ffmpeg_bin, "-y", "-i", caminho_mkv,
            "-map", mapa_audio,
            "-vn", "-af", "highpass=f=100,lowpass=f=7500,dynaudnorm",
            "-ar", "16000", "-ac", "1", "-c:a", "pcm_s16le",
            caminho_extraido,
        ]
        res_ff = subprocess.run(
            comando_ffmpeg,
            check=False,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="ignore",
            creationflags=flags,
        )
        if res_ff.returncode != 0:
            erro_msg = res_ff.stderr.strip() or f"Código de saída {res_ff.returncode}"
            raise RuntimeError(f"Erro ao converter áudio com FFmpeg: {erro_msg}")
        return caminho_extraido, idioma_real

    caminho_extraido = os.path.join(pasta_destino, f"{nome_base}_ORIGINAL_AUDIO{selected_ext}")
    logger("Extraindo trilha de áudio original para transcrição...")
    comando_extrair = [mkvextract, "tracks", caminho_mkv, f"{track_id}:{caminho_extraido}"]
    resultado_extrair = subprocess.run(
        comando_extrair,
        check=False,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="ignore",
        creationflags=flags,
    )
    if resultado_extrair.returncode not in (0, 1):
        erro_msg = resultado_extrair.stderr.strip() or f"Código de saída {resultado_extrair.returncode}"
        raise RuntimeError(f"Erro ao extrair áudio do MKV: {erro_msg}")
    return caminho_extraido, idioma_real
