"""Testes unitários dedicados aos módulos e helpers extraídos na refatoração v2.10.0."""
from __future__ import annotations

import subprocess
from types import SimpleNamespace

from tradutor.cli import (
    CodigoSaidaCli,
    ResultadoExecucaoCli,
    _criar_resultado,
    _validar_entrada,
    _validar_precondicoes_video,
    construir_parser,
)
from tradutor.config import GerenciadorConfig
from tradutor.manipulador_midia import TrilhaMidia
from tradutor.manipulador_mkv import ManipuladorMkv
from tradutor.midia import extracao, inspecao, multiplexacao
from tradutor.servico_traducao import ServicoTraducao
from tradutor.tradutores.base import ExcecaoDisjuntorAberto


def test_servico_eh_erro_disjuntor():
    assert ServicoTraducao._eh_erro_disjuntor(ExcecaoDisjuntorAberto("aberto")) is True
    assert ServicoTraducao._eh_erro_disjuntor(RuntimeError("Circuit Breaker active")) is True
    assert ServicoTraducao._eh_erro_disjuntor(RuntimeError("Disjuntor em cooldown")) is True
    assert ServicoTraducao._eh_erro_disjuntor(TimeoutError("network timeout")) is False


def test_servico_normalizar_linhas_traduzidas_preserva_vazias_intermediarias():
    assert ServicoTraducao._normalizar_linhas_traduzidas("A\n\nC\n", 3) == ["A", "", "C"]
    assert ServicoTraducao._normalizar_linhas_traduzidas("A\nB", 2) == ["A", "B"]
    assert ServicoTraducao._normalizar_linhas_traduzidas("Somente uma", 3) == ["Somente uma"]


def test_servico_preparar_textos_lote_normaliza_quebras():
    eventos = [
        SimpleNamespace(text="Linha 1\r\nLinha 2"),
        SimpleNamespace(text=r"Fala A\NFala B\nFim"),
    ]
    preparados = ServicoTraducao._preparar_textos_lote(eventos, [0, 1])
    assert preparados == [
        r"Linha 1 \N Linha 2",
        r"Fala A \N Fala B \n Fim",
    ]


def test_cli_criar_resultado_calcula_elapsed():
    res = _criar_resultado(
        "SUCESSO",
        CodigoSaidaCli.SUCESSO,
        "video.mkv",
        "pt",
        "Anime",
        100.0,
        glossary_terms_count=12,
    )
    assert isinstance(res, ResultadoExecucaoCli)
    assert res.exit_code == 0
    assert res.glossary_terms_count == 12
    assert res.elapsed_seconds >= 0.0


def test_cli_validar_entrada_casos_puros(tmp_path):
    parser = construir_parser()

    args_inv = parser.parse_args(["-i", str(tmp_path / "a.mkv"), "-d", "klingon"])
    res_inv = _validar_entrada(args_inv, str(tmp_path / "a.mkv"), 0.0)
    assert isinstance(res_inv, ResultadoExecucaoCli)
    assert res_inv.exit_code == CodigoSaidaCli.ERRO_FATAL_ARQUIVO

    args_aus = parser.parse_args(["-i", str(tmp_path / "inexistente.srt"), "-d", "pt"])
    res_aus = _validar_entrada(args_aus, str(tmp_path / "inexistente.srt"), 0.0)
    assert isinstance(res_aus, ResultadoExecucaoCli)
    assert res_aus.exit_code == CodigoSaidaCli.ERRO_FATAL_ARQUIVO

    vid = tmp_path / "ep01.mp4"
    vid.write_bytes(b"mp4")
    args_ok = parser.parse_args(["-i", str(vid), "-s", "jpn", "-d", "pt-br"])
    validacao_vid = _validar_entrada(args_ok, str(vid), 0.0)
    assert validacao_vid == ("ja", "pt", True)

    srt = tmp_path / "ep01.srt"
    srt.write_text("1\n00:00:01,000 --> 00:00:02,000\nHi\n", encoding="utf-8")
    validacao_srt = _validar_entrada(args_ok, str(srt), 0.0)
    assert validacao_srt == ("ja", "pt", False)


def test_cli_validar_precondicoes_video_casos_puros(tmp_path, mocker):
    parser = construir_parser()
    vid = str(tmp_path / "ep.mkv")

    args_base = parser.parse_args(["-i", vid, "-d", "pt", "--skip-if-target-exists"])
    mocker.patch.object(GerenciadorConfig, "check_dependencies", return_value=False)
    res_dep = _validar_precondicoes_video(vid, "en", "pt", args_base, 0.0)
    assert res_dep is not None
    assert res_dep.exit_code == CodigoSaidaCli.DEPENDENCIA_AUSENTE

    mocker.patch.object(GerenciadorConfig, "check_dependencies", return_value=True)
    mocker.patch.object(ManipuladorMkv, "listar_idiomas_legendas", return_value=["eng", "por"])
    res_skip = _validar_precondicoes_video(vid, "en", "pt", args_base, 0.0)
    assert res_skip is not None
    assert res_skip.exit_code == CodigoSaidaCli.IGNORADO_IDIOMA_EXISTENTE
    assert res_skip.source_lang_detected == "por"

    args_sem_skip = parser.parse_args(["-i", vid, "-d", "pt"])
    mocker.patch.object(ManipuladorMkv, "identificar_mkvs_sem_legenda", return_value={vid})
    res_sem_sub = _validar_precondicoes_video(vid, "en", "pt", args_sem_skip, 0.0)
    assert res_sem_sub is not None
    assert res_sem_sub.exit_code == CodigoSaidaCli.SEM_LEGENDA_DISPONIVEL

    mocker.patch.object(ManipuladorMkv, "identificar_mkvs_sem_legenda", return_value=set())
    assert _validar_precondicoes_video(vid, "en", "pt", args_sem_skip, 0.0) is None


def test_midia_inspecao_deteccao_e_selecao():
    assert inspecao.detectar_formato("SubStationAlpha", "S_TEXT/ASS") == ".ass"
    assert inspecao.detectar_formato("mov_text", "tx3g") == ".srt"
    assert inspecao.detectar_formato("VobSub", "S_VOBSUB") is None
    assert inspecao.detectar_formato_audio("Opus", "A_OPUS") == ".opus"
    assert inspecao.detectar_formato_audio("desconhecido", "") == ".mka"

    info = {
        "tracks": [
            {"id": 1, "type": "subtitles", "codec": "SubRip/SRT", "properties": {"language": "eng", "codec_id": "S_TEXT/UTF8"}},
            {"id": 2, "type": "subtitles", "codec": "SubStationAlpha", "properties": {"language": "jpn", "codec_id": "S_TEXT/ASS"}},
            {"id": 3, "type": "audio", "codec": "AAC", "properties": {"language": "jpn", "codec_id": "A_AAC"}},
        ]
    }
    assert inspecao.selecionar_trilha(info, "jpn") == (2, ".ass", "jpn")
    assert inspecao.selecionar_trilha(info, "fre") == (1, ".srt", "eng")
    assert inspecao.selecionar_trilha_audio(info, "jpn") == (3, ".aac", "jpn")


def test_midia_extracao_mkv_e_mp4_direta(tmp_path, mocker):
    mocker.patch.object(GerenciadorConfig, "get_mkv_bins", return_value=("mkvmerge.exe", "mkvextract.exe"))
    mock_run = mocker.patch("subprocess.run", return_value=subprocess.CompletedProcess(args=[], returncode=0))

    dest_mkv = str(tmp_path / "leg.ass")
    assert extracao.extrair_trilha("video.mkv", 2, dest_mkv) == dest_mkv
    assert mock_run.call_args[0][0] == ["mkvextract.exe", "tracks", "video.mkv", f"2:{dest_mkv}"]

    dest_mp4 = str(tmp_path / "leg.srt")
    res_mp4 = extracao.extrair_trilha(
        "video.mp4",
        4,
        dest_mp4,
        localizar_ffmpeg=lambda: "ffmpeg.exe",
        listar_trilhas_fn=lambda _: [
            TrilhaMidia(id=0, tipo="video"),
            TrilhaMidia(id=4, tipo="subtitles", formato=".srt"),
        ],
    )
    assert res_mp4 == dest_mp4
    cmd_ff = mock_run.call_args[0][0]
    assert cmd_ff[0] == "ffmpeg.exe"
    assert cmd_ff[cmd_ff.index("-map") + 1] == "0:s:0"


def test_midia_multiplexacao_mp4_webm_mkv(tmp_path, mocker):
    mocker.patch.object(GerenciadorConfig, "get_mkv_bins", return_value=("mkvmerge.exe", "mkvextract.exe"))
    mock_run = mocker.patch("subprocess.run", return_value=subprocess.CompletedProcess(args=[], returncode=0, stderr=""))

    logs = []
    out_mp4 = str(tmp_path / "out.mp4")
    assert multiplexacao.embutir_legenda("in.mp4", "sub.srt", out_mp4, "pt", logs.append, localizar_ffmpeg=lambda: "ffmpeg.exe") == out_mp4
    assert "mov_text" in mock_run.call_args[0][0]

    out_webm = str(tmp_path / "out.webm")
    assert multiplexacao.embutir_legenda("in.webm", "sub.srt", out_webm, "pt", logs.append, localizar_ffmpeg=lambda: "ffmpeg.exe") == out_webm
    assert "webvtt" in mock_run.call_args[0][0]

    out_mkv = str(tmp_path / "out.mkv")
    assert multiplexacao.embutir_legenda("in.mkv", "sub.srt", out_mkv, "pt", logs.append) == out_mkv
    assert mock_run.call_args[0][0][0] == "mkvmerge.exe"


def test_manipulador_mkv_fachada_delega_para_midia(mocker):
    assert ManipuladorMkv._detectar_formato("SubRip/SRT", "S_TEXT/UTF8") == ".srt"
    assert ManipuladorMkv._detectar_formato_audio("FLAC", "A_FLAC") == ".flac"
    mocker.patch.object(ManipuladorMkv, "listar_trilhas", return_value=[TrilhaMidia(id=7, tipo="subtitles")])
    assert ManipuladorMkv._resolver_indice_legenda_ffmpeg("ep.mp4", 7) == 0


def test_build_alvo_cli_usa_console_e_todos_mantem_windowed(monkeypatch, mocker):
    import importlib.util
    import os
    import sys

    caminho_build = os.path.abspath(
        os.path.join(os.path.dirname(__file__), "../../packaging/build.py")
    )
    spec = importlib.util.spec_from_file_location("tdl_packaging_build", caminho_build)
    build = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(build)

    mock_run = mocker.patch.object(build.subprocess, "run")

    monkeypatch.setattr(sys, "argv", ["build.py", "--alvo", "cli", "--onefile"])
    build.main()
    assert mock_run.call_count == 1
    cmd_cli = mock_run.call_args[0][0]
    assert "--console" in cmd_cli
    assert "--windowed" not in cmd_cli
    assert "--onefile" in cmd_cli
    assert "TradutorLegendas_CLI" in cmd_cli

    mock_run.reset_mock()
    monkeypatch.setattr(sys, "argv", ["build.py", "--alvo", "todos"])
    build.main()
    assert mock_run.call_count == 2
    cmds_todos = [call.args[0] for call in mock_run.call_args_list]
    assert all("--windowed" in cmd for cmd in cmds_todos)
    assert all("--console" not in cmd for cmd in cmds_todos)
    nomes = [cmd[cmd.index("--name") + 1] for cmd in cmds_todos]
    assert nomes == ["TradutorLegendas", "TradutorLegendas_Classico"]
