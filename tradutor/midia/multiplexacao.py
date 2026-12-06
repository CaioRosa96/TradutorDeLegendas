"""Multiplexação de legendas traduzidas em contêineres MKV, MP4 e WebM."""
from __future__ import annotations

import os
import subprocess

from ..config import GerenciadorConfig
from ..idiomas import Idiomas


def _remover_saida_parcial(caminho_saida: str) -> None:
    """Remove arquivo de saída corrompido ou incompleto em caso de falha de muxing."""
    if os.path.exists(caminho_saida):
        try:
            os.remove(caminho_saida)
        except OSError:
            pass


def _executar_mux_ffmpeg(
    ffmpeg_bin: str,
    caminho_mkv_original: str,
    caminho_legenda_traduzida: str,
    caminho_saida: str,
    codec_legenda: str,
    codigo_mkv: str,
    nome_trilha: str,
) -> subprocess.CompletedProcess:
    """Monta e executa a multiplexação via FFmpeg preservando fluxos de vídeo e áudio."""
    cmd_ff = [
        ffmpeg_bin, "-y",
        "-i", caminho_mkv_original,
        "-i", caminho_legenda_traduzida,
        "-map", "0:v",
        "-map", "0:a?",
        "-map", "1:0",
        "-c:v", "copy",
        "-c:a", "copy",
        "-c:s", codec_legenda,
        "-metadata:s:s:0", f"language={codigo_mkv}",
        "-metadata:s:s:0", f"title={nome_trilha}",
        "-disposition:s:0", "default",
        caminho_saida,
    ]
    return subprocess.run(
        cmd_ff,
        check=False,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="ignore",
        timeout=600,
        creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0,
    )


def embutir_legenda(
    caminho_mkv_original: str,
    caminho_legenda_traduzida: str,
    caminho_saida: str,
    idioma_destino: str,
    logger,
    *,
    localizar_ffmpeg=None,
) -> str:
    """Embute a legenda traduzida no contêiner (.mkv via mkvmerge/ffmpeg, .mp4/.webm via ffmpeg)."""
    codigo_mkv, nome_trilha = Idiomas.destino_para_mkv(idioma_destino)
    saida_lower = caminho_saida.lower()
    obter_ffmpeg = localizar_ffmpeg or GerenciadorConfig.get_ffmpeg_path

    logger(f"Criando novo contêiner de vídeo ({os.path.basename(caminho_saida)})...")

    if saida_lower.endswith((".mp4", ".webm")):
        ffmpeg_bin = obter_ffmpeg()
        if not ffmpeg_bin:
            raise RuntimeError("FFmpeg não encontrado para multiplexar contêiner .mp4/.webm.")
        codec_legenda = "mov_text" if saida_lower.endswith(".mp4") else "webvtt"
        res_ff = _executar_mux_ffmpeg(
            ffmpeg_bin, caminho_mkv_original, caminho_legenda_traduzida,
            caminho_saida, codec_legenda, codigo_mkv, nome_trilha,
        )
        if res_ff.returncode != 0:
            _remover_saida_parcial(caminho_saida)
            detalhe = res_ff.stderr.strip() or f"Código de saída {res_ff.returncode}"
            raise RuntimeError(
                f"Erro ao embutir legenda no contêiner {os.path.splitext(caminho_saida)[1]}: {detalhe}"
            )
        return caminho_saida

    mkvmerge, _ = GerenciadorConfig.get_mkv_bins()
    comando_mux = [
        mkvmerge,
        "-o", caminho_saida,
        caminho_mkv_original,
        "--default-track-flag", "0:yes",
        "--language", f"0:{codigo_mkv}",
        "--track-name", f"0:{nome_trilha}",
        caminho_legenda_traduzida,
    ]

    try:
        resultado_mux = subprocess.run(
            comando_mux,
            check=False,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="ignore",
            timeout=600,
            creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0,
        )
        if resultado_mux.returncode not in (0, 1):
            ffmpeg_bin = obter_ffmpeg() if not caminho_mkv_original.lower().endswith(".mkv") else None
            if ffmpeg_bin:
                codec_sub = "ass" if caminho_legenda_traduzida.lower().endswith(".ass") else "srt"
                res_fb = _executar_mux_ffmpeg(
                    ffmpeg_bin, caminho_mkv_original, caminho_legenda_traduzida,
                    caminho_saida, codec_sub, codigo_mkv, nome_trilha,
                )
                if res_fb.returncode == 0:
                    return caminho_saida

            _remover_saida_parcial(caminho_saida)
            erro_detalhe = resultado_mux.stderr.strip() or f"Código de saída {resultado_mux.returncode}"
            raise RuntimeError(f"Erro ao embutir a legenda traduzida no MKV final: {erro_detalhe}")

        if resultado_mux.returncode == 1:
            logger("[AVISO] mkvmerge concluiu a multiplexação com alertas (warnings).")
        return caminho_saida
    except Exception as e:
        if isinstance(e, RuntimeError):
            raise
        raise RuntimeError(f"Erro ao executar mkvmerge: {e}") from e
