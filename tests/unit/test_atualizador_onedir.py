"""Testes offline de auto-update --onedir: SHA-256, ZipSlip, .bak, rollback e preservacao."""
from __future__ import annotations

import hashlib
import io
import os
import zipfile
from pathlib import Path
from unittest.mock import MagicMock

import pytest

from tradutor.atualizador import (
    AplicadorAtualizacaoOnedir,
    ErroAtualizacao,
    PlanoAtualizacaoOnedir,
    ResultadoAtualizacao,
    VerificadorAtualizacao,
    parsear_sha256sums,
    validar_url_github_https,
    verificar_sha256,
)


def _criar_zip_onedir_bytes(
    exe_bytes: bytes = b"EXE-V2",
    dll_bytes: bytes = b"DLL-V2",
    incluir_internal: bool = True,
    entrada_extra: tuple[str, bytes] | None = None,
) -> tuple[bytes, str]:
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        zf.writestr("TradutorLegendas/TradutorLegendas.exe", exe_bytes)
        if incluir_internal:
            zf.writestr("TradutorLegendas/_internal/core.dll", dll_bytes)
        zf.writestr("TradutorLegendas/LICENSES/MIT.txt", b"MIT V2")
        zf.writestr("TradutorLegendas/.env.example", b"GEMINI_API_KEY=\n")
        zf.writestr("TradutorLegendas/glossario.txt", b"PadraoNovo\n")
        zf.writestr("TradutorLegendas/glossarios/Bleach.txt", b"SobrescreverNaoPode\n")
        zf.writestr("TradutorLegendas/glossarios/NovoAnime.txt", b"Frieren\n")
        zf.writestr("TradutorLegendas/bin/LEIA-ME.txt", b"Sidecar\n")
        if entrada_extra is not None:
            zf.writestr(entrada_extra[0], entrada_extra[1])
    dados = buf.getvalue()
    return dados, hashlib.sha256(dados).hexdigest().lower()


def _popular_instalacao_usuario(pasta_app: Path) -> None:
    (pasta_app / "_internal").mkdir(parents=True)
    (pasta_app / "LICENSES").mkdir()
    (pasta_app / "glossarios").mkdir()
    (pasta_app / "bin" / "gpu-vulkan").mkdir(parents=True)

    (pasta_app / "TradutorLegendas.exe").write_bytes(b"EXE-V1-ORIGINAL")
    (pasta_app / "_internal" / "old.dll").write_bytes(b"DLL-V1-ORIGINAL")
    (pasta_app / "LICENSES" / "MIT.txt").write_bytes(b"MIT V1")

    # Dados sagrados do usuario que DEVEM permanecer intactos
    (pasta_app / ".env").write_text("GEMINI_API_KEY=chave_real_usuario\n", encoding="utf-8")
    (pasta_app / "preferencias.json").write_text('{"tema": "ms_dos"}', encoding="utf-8")
    (pasta_app / "cache_traducoes.db").write_bytes(b"SQLITE-MAIN")
    (pasta_app / "cache_traducoes.db-wal").write_bytes(b"SQLITE-WAL")
    (pasta_app / "cache_traducoes.db-shm").write_bytes(b"SQLITE-SHM")
    (pasta_app / "glossario.txt").write_text("TermoUsuarioGlobal\n", encoding="utf-8")
    (pasta_app / "glossarios" / "Bleach.txt").write_text("IchigoCustomizado\n", encoding="utf-8")
    (pasta_app / "bin" / "whisper-small.llamafile").write_bytes(b"MODELO-CPU")
    (pasta_app / "bin" / "gpu-vulkan" / "whisper-cli.exe").write_bytes(b"RUNTIME-VK")


def _sessao_stream_falsa(zip_bytes: bytes, status_code: int = 200) -> MagicMock:
    resp = MagicMock()
    resp.status_code = status_code
    resp.headers = {"content-length": str(len(zip_bytes))}
    resp.iter_content = lambda chunk_size=65536: [zip_bytes[i : i + chunk_size] for i in range(0, len(zip_bytes), chunk_size)]
    resp.__enter__ = lambda self: self
    resp.__exit__ = lambda self, *_: False
    sessao = MagicMock()
    sessao.get.return_value = resp
    return sessao


def test_validacao_url_e_parse_sha256sums(tmp_path: Path) -> None:
    validar_url_github_https("https://github.com/CaioRosa96/TradutorDeLegendas/releases/download/v2.14.0/a.zip")
    with pytest.raises(ErroAtualizacao):
        validar_url_github_https("http://github.com/inseguro.zip")
    with pytest.raises(ErroAtualizacao):
        validar_url_github_https("https://atacante.exemplo.com/TradutorLegendas.zip")

    arq = tmp_path / "teste.bin"
    arq.write_bytes(b"abc")
    sha = hashlib.sha256(b"abc").hexdigest()
    assert verificar_sha256(str(arq), f"sha256:{sha}") is True
    assert verificar_sha256(str(arq), "invalido") is False

    mapa = parsear_sha256sums(f"# comentario\n{sha}  *TradutorLegendas-v2.14.0-win64.zip\nlinha_ruim\n")
    assert mapa == {"tradutorlegendas-v2.14.0-win64.zip": sha}


def test_verificador_resolve_asset_onedir_e_sha256sums(tmp_path: Path, mocker) -> None:
    pasta_app = tmp_path / "app"
    (pasta_app / "_internal").mkdir(parents=True)
    sha_zip = "a" * 64

    resp_release = MagicMock(status_code=200)
    resp_release.json.return_value = {
        "tag_name": "v2.14.0",
        "html_url": "https://github.com/CaioRosa96/TradutorDeLegendas/releases/tag/v2.14.0",
        "assets": [
            {
                "name": "TradutorLegendas-v2.14.0-Setup.exe",
                "browser_download_url": "https://github.com/CaioRosa96/TradutorDeLegendas/releases/download/v2.14.0/TradutorLegendas-v2.14.0-Setup.exe",
            },
            {
                "name": "TradutorLegendas-v2.14.0-win64.zip",
                "browser_download_url": "https://github.com/CaioRosa96/TradutorDeLegendas/releases/download/v2.14.0/TradutorLegendas-v2.14.0-win64.zip",
            },
            {
                "name": "SHA256SUMS.txt",
                "browser_download_url": "https://github.com/CaioRosa96/TradutorDeLegendas/releases/download/v2.14.0/SHA256SUMS.txt",
            },
        ],
    }
    resp_sums = MagicMock(status_code=200, text=f"{sha_zip}  TradutorLegendas-v2.14.0-win64.zip\n")
    mocker.patch("tradutor.atualizador.requests.get", side_effect=[resp_release, resp_sums])
    mocker.patch.object(VerificadorAtualizacao, "executando_onedir", return_value=True)

    res = VerificadorAtualizacao.verificar(versao_atual="2.13.0", diretorio_app=str(pasta_app))
    assert res.sucesso and res.atualizacao_disponivel
    assert res.nome_asset == "TradutorLegendas-v2.14.0-win64.zip"
    assert res.sha256_esperado == sha_zip
    assert res.pode_auto_atualizar is True


def test_preparar_atualizacao_bloqueia_sha_divergente_zipslip_e_layout_invalido(tmp_path: Path) -> None:
    pasta_app = tmp_path / "app"
    pasta_app.mkdir()
    url_valida = "https://objects.githubusercontent.com/pacote.zip"

    # 1. Hash ausente
    aplicador_vazio = AplicadorAtualizacaoOnedir(sessao=_sessao_stream_falsa(b"123"))
    with pytest.raises(ErroAtualizacao, match="ausente ou invalido"):
        aplicador_vazio.preparar_atualizacao(url_valida, "", "v2.14.0", str(pasta_app))

    # 2. Hash divergente
    zip_ok, _ = _criar_zip_onedir_bytes()
    aplicador_div = AplicadorAtualizacaoOnedir(sessao=_sessao_stream_falsa(zip_ok))
    with pytest.raises(ErroAtualizacao, match="SHA-256"):
        aplicador_div.preparar_atualizacao(url_valida, "f" * 64, "v2.14.0", str(pasta_app))

    # 3. ZipSlip bloqueado
    zip_slip, sha_slip = _criar_zip_onedir_bytes(entrada_extra=("../../escape.dll", b"MALICIOSO"))
    aplicador_slip = AplicadorAtualizacaoOnedir(sessao=_sessao_stream_falsa(zip_slip))
    with pytest.raises(ErroAtualizacao, match="ZipSlip"):
        aplicador_slip.preparar_atualizacao(url_valida, sha_slip, "v2.14.0", str(pasta_app))

    # 4. Layout sem _internal/ bloqueado
    zip_sem_int, sha_sem_int = _criar_zip_onedir_bytes(incluir_internal=False)
    aplicador_layout = AplicadorAtualizacaoOnedir(sessao=_sessao_stream_falsa(zip_sem_int))
    with pytest.raises(ErroAtualizacao, match="_internal"):
        aplicador_layout.preparar_atualizacao(url_valida, sha_sem_int, "v2.14.0", str(pasta_app))


def test_aplicar_onedir_sucesso_preserva_dados_usuario_e_remove_bak(tmp_path: Path) -> None:
    pasta_app = tmp_path / "instalacao"
    _popular_instalacao_usuario(pasta_app)

    zip_bytes, sha = _criar_zip_onedir_bytes(exe_bytes=b"EXE-V2-NOVO", dll_bytes=b"DLL-V2-NOVA")
    aplicador = AplicadorAtualizacaoOnedir(sessao=_sessao_stream_falsa(zip_bytes))
    res = ResultadoAtualizacao(
        sucesso=True,
        atualizacao_disponivel=True,
        versao_atual="v2.13.0",
        versao_remota="v2.14.0",
        url_download="https://github.com/CaioRosa96/TradutorDeLegendas/releases/tag/v2.14.0",
        nome_asset="TradutorLegendas-v2.14.0-win64.zip",
        url_asset="https://objects.githubusercontent.com/TradutorLegendas-v2.14.0-win64.zip",
        sha256_esperado=sha,
        pode_auto_atualizar=True,
    )

    progresso_vals: list[float] = []
    plano = VerificadorAtualizacao.aplicar_atualizacao_onedir(
        res,
        diretorio_app=str(pasta_app),
        aplicador=aplicador,
        usar_script_externo=False,
        ao_progredir=progresso_vals.append,
    )
    assert isinstance(plano, PlanoAtualizacaoOnedir)
    assert progresso_vals and progresso_vals[-1] == 1.0

    # Artefatos da aplicacao atualizados e backups .bak limpos
    assert (pasta_app / "TradutorLegendas.exe").read_bytes() == b"EXE-V2-NOVO"
    assert (pasta_app / "_internal" / "core.dll").read_bytes() == b"DLL-V2-NOVA"
    assert not (pasta_app / "_internal" / "old.dll").exists()
    assert not (pasta_app / "TradutorLegendas.exe.bak").exists()
    assert not (pasta_app / "_internal.bak").exists()
    assert not os.path.exists(plano.diretorio_staging)

    # Dados do usuario preservados integralmente
    assert (pasta_app / ".env").read_text(encoding="utf-8") == "GEMINI_API_KEY=chave_real_usuario\n"
    assert (pasta_app / "preferencias.json").read_text(encoding="utf-8") == '{"tema": "ms_dos"}'
    assert (pasta_app / "cache_traducoes.db").read_bytes() == b"SQLITE-MAIN"
    assert (pasta_app / "cache_traducoes.db-wal").read_bytes() == b"SQLITE-WAL"
    assert (pasta_app / "cache_traducoes.db-shm").read_bytes() == b"SQLITE-SHM"
    assert (pasta_app / "glossario.txt").read_text(encoding="utf-8") == "TermoUsuarioGlobal\n"
    assert (pasta_app / "glossarios" / "Bleach.txt").read_text(encoding="utf-8") == "IchigoCustomizado\n"
    assert (pasta_app / "glossarios" / "NovoAnime.txt").read_text(encoding="utf-8") == "Frieren\n"
    assert (pasta_app / "bin" / "whisper-small.llamafile").read_bytes() == b"MODELO-CPU"
    assert (pasta_app / "bin" / "gpu-vulkan" / "whisper-cli.exe").read_bytes() == b"RUNTIME-VK"


def test_aplicar_onedir_executa_rollback_automatico_em_falha(tmp_path: Path, mocker) -> None:
    pasta_app = tmp_path / "instalacao_rollback"
    _popular_instalacao_usuario(pasta_app)

    zip_bytes, sha = _criar_zip_onedir_bytes(exe_bytes=b"EXE-CORROMPIDO")
    aplicador = AplicadorAtualizacaoOnedir(sessao=_sessao_stream_falsa(zip_bytes))
    plano = aplicador.preparar_atualizacao(
        "https://objects.githubusercontent.com/update.zip",
        sha,
        "v2.14.0",
        str(pasta_app),
    )

    mocker.patch("tradutor.aplicador_atualizacao.shutil.copytree", side_effect=OSError("Disco cheio"))
    with pytest.raises(ErroAtualizacao, match="rollback executado"):
        aplicador.aplicar_em_diretorio(plano)

    # Verifica que o rollback restaurou os originais a partir dos .bak
    assert (pasta_app / "TradutorLegendas.exe").read_bytes() == b"EXE-V1-ORIGINAL"
    assert (pasta_app / "_internal" / "old.dll").read_bytes() == b"DLL-V1-ORIGINAL"
    assert not (pasta_app / "TradutorLegendas.exe.bak").exists()
    assert not (pasta_app / "_internal.bak").exists()
    assert (pasta_app / ".env").read_text(encoding="utf-8") == "GEMINI_API_KEY=chave_real_usuario\n"
    assert (pasta_app / "cache_traducoes.db").read_bytes() == b"SQLITE-MAIN"

    # Limpa staging do teste
    import shutil

    shutil.rmtree(plano.diretorio_staging, ignore_errors=True)


def test_geracao_e_disparo_script_cmd_substituicao(tmp_path: Path, mocker) -> None:
    pasta_app = tmp_path / "app_cmd"
    _popular_instalacao_usuario(pasta_app)
    zip_bytes, sha = _criar_zip_onedir_bytes()
    aplicador = AplicadorAtualizacaoOnedir(sessao=_sessao_stream_falsa(zip_bytes))
    plano = aplicador.preparar_atualizacao(
        "https://objects.githubusercontent.com/update.zip",
        sha,
        "v2.14.0",
        str(pasta_app),
    )

    caminho_cmd = aplicador.gerar_script_substituicao(plano, pid_atual=4242)
    texto_cmd = Path(caminho_cmd).read_text(encoding="utf-8")
    assert 'set "TARGET_PID=4242"' in texto_cmd
    assert "%EXE_NAME%.bak" in texto_cmd
    assert "_internal.bak" in texto_cmd
    assert ":rollback" in texto_cmd

    mock_popen = mocker.patch("tradutor.aplicador_atualizacao.subprocess.Popen")
    assert aplicador.disparar_script_substituicao(caminho_cmd) is True
    mock_popen.assert_called_once()

    import shutil

    shutil.rmtree(plano.diretorio_staging, ignore_errors=True)
