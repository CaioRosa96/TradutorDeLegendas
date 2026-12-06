"""Testes offline de packaging --onedir, Inno Setup 6, SHA256SUMS.txt e release_notes."""
from __future__ import annotations

import hashlib
import importlib.util
import os
import zipfile
from pathlib import Path
from typing import Any

import pytest

RAIZ_REPO = Path(__file__).resolve().parents[2]


def _carregar_modulo(nome: str, rel_path: str) -> Any:
    caminho = str(RAIZ_REPO / rel_path)
    spec = importlib.util.spec_from_file_location(nome, caminho)
    assert spec is not None and spec.loader is not None
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def test_iss_privilegios_minimos_e_preservacao_dados() -> None:
    conteudo = (RAIZ_REPO / "packaging" / "tradutor_setup.iss").read_text(encoding="utf-8")
    assert "PrivilegesRequired=lowest" in conteudo
    assert r"DefaultDirName={localappdata}\Programs\TradutorLegendas" in conteudo
    assert r'Name: "{app}\_internal"' in conteudo
    assert "onlyifdoesntexist" in conteudo


def test_inno_installer_sha256_staging_e_compilacao(tmp_path: Path, mocker) -> None:
    inno = _carregar_modulo("test_inno_mod", "packaging/inno_installer.py")

    arq_a = tmp_path / "dist" / "b_artefato.zip"
    arq_b = tmp_path / "dist" / "a_setup.exe"
    arq_a.parent.mkdir(parents=True)
    arq_a.write_bytes(b"conteudo zip")
    arq_b.write_bytes(b"conteudo exe")

    sums_path = Path(inno.gravar_sha256sums(str(arq_a.parent), [str(arq_a), str(arq_b), str(arq_a)]))
    linhas = sums_path.read_text(encoding="utf-8").splitlines()
    assert len(linhas) == 2
    assert linhas[0].endswith("  a_setup.exe")
    assert linhas[1].endswith("  b_artefato.zip")
    assert linhas[0].split()[0] == hashlib.sha256(b"conteudo exe").hexdigest()

    # localizar_iscc custom e ausente
    falso_iscc = tmp_path / "ISCC.exe"
    falso_iscc.write_bytes(b"MZ")
    assert inno.localizar_iscc(str(falso_iscc)) == str(falso_iscc)

    mocker.patch.object(inno.shutil, "which", return_value=None)
    mocker.patch.dict(os.environ, {"ProgramFiles(x86)": "", "ProgramFiles": "", "LocalAppData": ""})
    assert inno.localizar_iscc(None) is None
    with pytest.raises(FileNotFoundError):
        inno.compilar_instalador_inno(str(tmp_path), "2.14.0", lambda *_: True, iscc_exec=None)

    # Simulacao completa de compilar_instalador_inno
    base = tmp_path / "proj"
    pasta_app = base / "dist" / "TradutorLegendas"
    (pasta_app / "_internal").mkdir(parents=True)
    (pasta_app / "TradutorLegendas.exe").write_bytes(b"EXE")
    (pasta_app / ".env").write_text("SEGREDO=1", encoding="utf-8")
    (base / "packaging").mkdir(parents=True)
    iss = base / "packaging" / "tradutor_setup.iss"
    iss.write_text("; dummy iss", encoding="utf-8")

    def _simular_iscc(cmd: list[str], cwd: str, check: bool) -> None:
        assert any(arg == "/DAppVersion=2.14.0" for arg in cmd)
        staging = base / "build" / "inno_staging"
        assert (staging / "TradutorLegendas.exe").is_file()
        assert not (staging / ".env").exists()
        (base / "dist" / "TradutorLegendas-v2.14.0-Setup.exe").write_bytes(b"SETUP")

    mocker.patch.object(inno.subprocess, "run", side_effect=_simular_iscc)
    setup_gerado = inno.compilar_instalador_inno(
        str(base),
        "v2.14.0",
        lambda parts, _eh_dir: parts[-1] != ".env",
        iscc_exec=str(falso_iscc),
    )
    assert os.path.isfile(setup_gerado)
    assert not (base / "build" / "inno_staging").exists()


def test_build_onedir_licencas_filtro_e_release_completa(tmp_path: Path, mocker) -> None:
    build = _carregar_modulo("test_build_mod", "packaging/build.py")

    with pytest.raises(ValueError):
        build.validar_comando_sem_binarios_terceiros(["pyinstaller", "--add-binary", "x;."])

    # Prepara arvore base simulada
    (tmp_path / "LICENSES").mkdir()
    (tmp_path / "LICENSES" / "MIT-TradutorDeLegendas.txt").write_text("MIT", encoding="utf-8")
    (tmp_path / "LICENSE").write_text("MIT ROOT", encoding="utf-8")
    (tmp_path / "THIRD_PARTY_NOTICES.md").write_text("NOTICES", encoding="utf-8")
    (tmp_path / "glossario.txt").write_text("Goku\n", encoding="utf-8")
    (tmp_path / ".env.example").write_text("GEMINI_API_KEY=\n", encoding="utf-8")
    (tmp_path / "glossarios").mkdir()
    (tmp_path / "glossarios" / "Bleach.txt").write_text("Ichigo\n", encoding="utf-8")

    pasta_app = tmp_path / "dist" / "TradutorLegendas"
    (pasta_app / "_internal").mkdir(parents=True)
    (pasta_app / "TradutorLegendas.exe").write_bytes(b"EXE-ONEDIR")
    (pasta_app / "_internal" / "python311.dll").write_bytes(b"DLL")

    build.montar_distribuicao_onedir(str(tmp_path), "TradutorLegendas")
    assert (pasta_app / "LICENSES" / "MIT-TradutorDeLegendas.txt").is_file()
    assert (pasta_app / "LICENSES" / "THIRD_PARTY_NOTICES.md").is_file()
    assert (pasta_app / "bin" / "LEIA-ME.txt").is_file()
    assert (pasta_app / ".env.example").is_file()

    # Injeta arquivos locais sensiveis e sidecars que NAO podem ir para o .zip
    (pasta_app / ".env").write_text("API_KEY=secreta", encoding="utf-8")
    (pasta_app / "preferencias.json").write_text("{}", encoding="utf-8")
    (pasta_app / "cache_traducoes.db").write_bytes(b"sqlite")
    (pasta_app / "cache_traducoes.db-wal").write_bytes(b"wal")
    (pasta_app / "TradutorLegendas.exe.bak").write_bytes(b"bak")
    (pasta_app / "logs").mkdir()
    (pasta_app / "logs" / "tradutor.log").write_text("log", encoding="utf-8")
    (pasta_app / "bin" / "whisper-small.llamafile").write_bytes(b"modelo")
    (pasta_app / "bin" / "gpu-vulkan").mkdir()
    (pasta_app / "bin" / "gpu-vulkan" / "whisper-cli.exe").write_bytes(b"vk")

    # Adiciona whisper-vulkan-win-x64.zip na dist para testar multi-artefato
    vk_zip = tmp_path / "dist" / "whisper-vulkan-win-x64.zip"
    vk_zip.write_bytes(b"VULKAN-ZIP")

    falso_setup = tmp_path / "dist" / "TradutorLegendas-v2.14.0-Setup.exe"
    inno_mod = build._carregar_inno_installer()
    mocker.patch.object(
        inno_mod,
        "compilar_instalador_inno",
        side_effect=lambda **_: (falso_setup.write_bytes(b"INNO-SETUP"), str(falso_setup))[1],
    )

    zips, setup_out, sums_out = build.empacotar_release_completa(
        str(tmp_path),
        versao="2.14.0",
        incluir_instalador=True,
    )
    assert len(zips) == 1
    assert setup_out == str(falso_setup)
    sums_texto = Path(sums_out).read_text(encoding="utf-8")
    assert "TradutorLegendas-v2.14.0-win64.zip" in sums_texto
    assert "TradutorLegendas-v2.14.0-Setup.exe" in sums_texto
    assert "whisper-vulkan-win-x64.zip" in sums_texto

    with zipfile.ZipFile(zips[0]) as zf:
        nomes = set(zf.namelist())
    assert "TradutorLegendas/TradutorLegendas.exe" in nomes
    assert "TradutorLegendas/_internal/python311.dll" in nomes
    assert "TradutorLegendas/LICENSES/MIT-TradutorDeLegendas.txt" in nomes
    assert "TradutorLegendas/bin/LEIA-ME.txt" in nomes
    assert not any(".env" in n and not n.endswith(".env.example") for n in nomes)
    assert not any("preferencias.json" in n or ".db" in n or ".bak" in n for n in nomes)
    assert not any("llamafile" in n or "gpu-vulkan" in n for n in nomes)


def test_release_notes_extracao_e_fallback(tmp_path: Path) -> None:
    rn = _carregar_modulo("test_rn_mod", "packaging/release_notes.py")
    changelog = tmp_path / "CHANGELOG.md"
    changelog.write_text(
        "# Changelog\n\n## [2.14.0] - 2026-12-06\n\n### Adicionado\n- Distribuicao --onedir.\n\n## [2.13.0] - 2026-12-01\n- Anterior.\n",
        encoding="utf-8",
    )
    notas = rn.gerar_notas_release(str(changelog), "v2.14.0")
    assert "Distribuicao --onedir." in notas
    assert "Anterior." not in notas
    assert "TradutorLegendas-v2.14.0-Setup.exe" in notas
    assert "TradutorLegendas-v2.14.0-win64.zip" in notas

    notas_fb = rn.gerar_notas_release(str(tmp_path / "ausente.md"), "9.9.9")
    assert "Novidades da v9.9.9" in notas_fb
