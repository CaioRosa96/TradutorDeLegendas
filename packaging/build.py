"""Script de automacao de build do Tradutor de Legendas para distribuicao Windows (--onedir / Sidecar)."""
from __future__ import annotations

import argparse
import importlib.util
import os
import shutil
import stat
import subprocess
import sys
import zipfile
from typing import Any

DIRETORIO_RAIZ = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

_ARQUIVOS_SENSIVEIS_RELEASE = frozenset({".env", ".env.local", "preferencias.json"})
_EXTENSOES_DADOS_LOCAIS = (".db", ".db-wal", ".db-shm", ".db-journal", ".log", ".bak")
_PASTAS_DADOS_LOCAIS = frozenset({"logs", "mkvtoolnix", "__pycache__"})
_TEXTO_LEIAME_BIN = (
    "Tradutor de Legendas - Pasta de Ferramentas Auxiliares (Sidecar)\n"
    "================================================================\n\n"
    "De acordo com os termos da GPLv2/LGPL (Mera Agregacao),\n"
    "nenhum utilitario externo (MKVToolNix, FFmpeg, Whisperfile, Runtime GPU)\n"
    "e embutido dentro do executavel TradutorLegendas.exe.\n\n"
    "Esta pasta 'bin/' armazena de forma independente modelos e runtimes\n"
    "baixados sob demanda pelo usuario, preservados entre atualizacoes.\n"
)


def _carregar_inno_installer() -> Any:
    nome_mod = "tdl_inno_installer"
    if nome_mod in sys.modules:
        return sys.modules[nome_mod]
    caminho = os.path.join(os.path.dirname(os.path.abspath(__file__)), "inno_installer.py")
    spec = importlib.util.spec_from_file_location(nome_mod, caminho)
    if spec is None or spec.loader is None:
        raise ImportError(f"Nao foi possivel carregar {caminho}")
    modulo = importlib.util.module_from_spec(spec)
    sys.modules[nome_mod] = modulo
    spec.loader.exec_module(modulo)
    return modulo


def _obter_versao_build(diretorio_raiz: str | None = None) -> str:
    raiz = diretorio_raiz or DIRETORIO_RAIZ
    if raiz not in sys.path:
        sys.path.insert(0, raiz)
    try:
        from tradutor.versao import InfoVersao

        return str(InfoVersao.NUMERO)
    except Exception:
        return "2.14.0"


def obter_pyinstaller_exec(diretorio_raiz: str | None = None) -> str:
    """Localiza o binario do PyInstaller no ambiente virtual ou no PATH."""
    raiz = diretorio_raiz or DIRETORIO_RAIZ
    no_venv = os.path.join(raiz, "venv", "Scripts", "pyinstaller.exe")
    if os.path.exists(no_venv):
        return no_venv
    return "pyinstaller"


def validar_comando_sem_binarios_terceiros(cmd: list[str]) -> None:
    """Garante conformidade GPLv2 certificando ausencia de --add-binary."""
    if "--add-binary" in cmd:
        raise ValueError("Violacao de conformidade GPLv2: --add-binary nao e permitido.")


def montar_comando_pyinstaller(
    alvo_script: str,
    nome_saida: str,
    modo_onefile: bool = False,
    modo_console: bool = False,
    diretorio_raiz: str | None = None,
) -> list[str]:
    """Monta os argumentos deterministas do PyInstaller (padrao --onedir)."""
    raiz = diretorio_raiz or DIRETORIO_RAIZ
    pyinstaller = obter_pyinstaller_exec(raiz)
    locales_origem = os.path.join(raiz, "tradutor", "locales")
    glossario_padrao = os.path.join(raiz, "glossario.txt")
    licenca_mit = os.path.join(raiz, "LICENSE")
    avisos_terceiros = os.path.join(raiz, "THIRD_PARTY_NOTICES.md")
    script_alvo = os.path.join(raiz, alvo_script)
    env_example = os.path.join(raiz, ".env.example")
    icone_app = os.path.join(raiz, "assets", "tradutor.ico")

    modo_flag = "--onefile" if modo_onefile else "--onedir"
    flag_janela = "--console" if modo_console else "--windowed"
    cmd = [
        pyinstaller,
        "--noconfirm",
        modo_flag,
        flag_janela,
        "--name",
        nome_saida,
        "--collect-data",
        "customtkinter",
        "--collect-data",
        "tkinterdnd2",
        "--add-data",
        f"{locales_origem};tradutor/locales",
        "--add-data",
        f"{glossario_padrao};.",
        "--add-data",
        f"{licenca_mit};.",
        "--add-data",
        f"{avisos_terceiros};.",
        "--add-data",
        f"{os.path.join(raiz, 'glossarios')};glossarios",
        "--distpath",
        os.path.join(raiz, "dist"),
        "--workpath",
        os.path.join(raiz, "build"),
        "--specpath",
        os.path.join(raiz, "packaging"),
    ]
    if os.path.isfile(env_example):
        cmd.extend(["--add-data", f"{env_example};."])
    if os.path.isfile(icone_app):
        cmd.extend(["--icon", icone_app])
    cmd.append(script_alvo)
    return cmd


def _copiar_licencas(diretorio_base: str, pasta_destino: str) -> None:
    licenses_dest = os.path.join(pasta_destino, "LICENSES")
    os.makedirs(licenses_dest, exist_ok=True)
    licenses_origem = os.path.join(diretorio_base, "LICENSES")
    if os.path.isdir(licenses_origem):
        shutil.copytree(licenses_origem, licenses_dest, dirs_exist_ok=True)
    for arq_raiz, arq_dest in (
        ("LICENSE", "MIT-TradutorDeLegendas.txt"),
        ("THIRD_PARTY_NOTICES.md", "THIRD_PARTY_NOTICES.md"),
    ):
        orig = os.path.join(diretorio_base, arq_raiz)
        dest = os.path.join(licenses_dest, arq_dest)
        if os.path.isfile(orig) and not os.path.isfile(dest):
            shutil.copy2(orig, dest)


def montar_distribuicao_onedir(
    diretorio_base: str,
    nome_saida: str = "TradutorLegendas",
    incluir_preferencias: bool = False,
) -> str:
    """Completa dist/<nome_saida>/ com LICENSES/, glossarios/, glossario.txt, .env.example e bin/."""
    pasta_destino = os.path.join(diretorio_base, "dist", nome_saida)
    os.makedirs(pasta_destino, exist_ok=True)
    _copiar_licencas(diretorio_base, pasta_destino)

    pasta_bin = os.path.join(pasta_destino, "bin")
    os.makedirs(pasta_bin, exist_ok=True)
    with open(os.path.join(pasta_bin, "LEIA-ME.txt"), "w", encoding="utf-8") as arq:
        arq.write(_TEXTO_LEIAME_BIN)

    for nome_arq in ("glossario.txt", ".env.example"):
        orig = os.path.join(diretorio_base, nome_arq)
        dest = os.path.join(pasta_destino, nome_arq)
        if os.path.isfile(orig):
            shutil.copy2(orig, dest)

    origem_gloss = os.path.join(diretorio_base, "glossarios")
    if os.path.isdir(origem_gloss):
        shutil.copytree(origem_gloss, os.path.join(pasta_destino, "glossarios"), dirs_exist_ok=True)

    if incluir_preferencias:
        pref = os.path.join(diretorio_base, "preferencias.json")
        if os.path.isfile(pref):
            shutil.copy2(pref, os.path.join(pasta_destino, "preferencias.json"))
    return pasta_destino


def _deve_incluir_na_release(rel_parts: tuple[str, ...], eh_dir: bool = False) -> bool:
    """Filtra segredos (.env), bancos locais, logs, backups e binarios sidecar em bin/."""
    if not rel_parts:
        return True
    topo = rel_parts[0].lower()
    nome = rel_parts[-1].lower()
    if topo in _PASTAS_DADOS_LOCAIS or any(p.lower() == "__pycache__" for p in rel_parts):
        return False
    if nome in _ARQUIVOS_SENSIVEIS_RELEASE or nome.endswith(_EXTENSOES_DADOS_LOCAIS):
        return False
    if topo == "bin":
        return len(rel_parts) == 1 if eh_dir else (len(rel_parts) == 2 and nome == "leia-me.txt")
    return True


def empacotar_zip_release(
    diretorio_base: str,
    versao: str | None = None,
    nome_saida: str = "TradutorLegendas",
) -> tuple[str, str]:
    """Empacota dist/<nome_saida>/ em <nome_saida>-v<versao>-win64.zip limpo e atualiza SHA256SUMS.txt."""
    ver = (versao or _obter_versao_build(diretorio_base)).strip().lstrip("vV")
    pasta_dist_raiz = os.path.join(diretorio_base, "dist")
    pasta_app = os.path.join(pasta_dist_raiz, nome_saida)
    if not os.path.isdir(pasta_app):
        raise FileNotFoundError(f"Diretorio compilado nao encontrado: {pasta_app}")

    caminho_zip = os.path.join(pasta_dist_raiz, f"{nome_saida}-v{ver}-win64.zip")
    caminho_zip_tmp = f"{caminho_zip}.tmp"
    with zipfile.ZipFile(caminho_zip_tmp, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for raiz, dirs, files in os.walk(pasta_app):
            rel_dir = os.path.relpath(raiz, pasta_app)
            parts_dir = () if rel_dir == "." else tuple(rel_dir.split(os.sep))
            dirs[:] = [d for d in sorted(dirs) if _deve_incluir_na_release(parts_dir + (d,), True)]
            for arq in sorted(files):
                parts_arq = parts_dir + (arq,)
                if _deve_incluir_na_release(parts_arq, False):
                    zf.write(os.path.join(raiz, arq), "/".join((nome_saida, *parts_arq)))

    os.replace(caminho_zip_tmp, caminho_zip)
    inno = _carregar_inno_installer()
    caminho_sums = str(inno.gravar_sha256sums(pasta_dist_raiz, (caminho_zip,)))
    return caminho_zip, caminho_sums


def empacotar_release_completa(
    diretorio_base: str,
    versao: str | None = None,
    incluir_instalador: bool = False,
    iscc_exec: str | None = None,
) -> tuple[list[str], str | None, str]:
    """Empacota .zip portatil(is), opcionalmente Setup.exe Inno Setup, e consolida SHA256SUMS.txt."""
    ver = (versao or _obter_versao_build(diretorio_base)).strip().lstrip("vV")
    pasta_dist = os.path.join(diretorio_base, "dist")
    pacotes_zip: list[str] = []

    for nome_alvo in ("TradutorLegendas", "TradutorLegendas_Classico"):
        if os.path.isdir(os.path.join(pasta_dist, nome_alvo)):
            caminho_zip, _ = empacotar_zip_release(diretorio_base, versao=ver, nome_saida=nome_alvo)
            pacotes_zip.append(caminho_zip)

    if not pacotes_zip:
        raise FileNotFoundError(f"Nenhum alvo --onedir encontrado em: {pasta_dist}")

    todos_artefatos = list(pacotes_zip)
    caminho_setup: str | None = None
    inno = _carregar_inno_installer()
    if incluir_instalador:
        caminho_setup = str(
            inno.compilar_instalador_inno(
                diretorio_base=diretorio_base,
                versao=ver,
                filtro_inclusao=_deve_incluir_na_release,
                iscc_exec=iscc_exec,
            )
        )
        todos_artefatos.append(caminho_setup)

    vulkan_zip = os.path.join(pasta_dist, "whisper-vulkan-win-x64.zip")
    if os.path.isfile(vulkan_zip):
        todos_artefatos.append(vulkan_zip)

    caminho_sums = str(inno.gravar_sha256sums(pasta_dist, todos_artefatos))
    return pacotes_zip, caminho_setup, caminho_sums


def desproteger_arquivos_dist(pasta_dist: str) -> None:
    """Remove atributos somente-leitura que impedem limpeza da pasta dist pelo PyInstaller."""
    if not os.path.isdir(pasta_dist):
        return
    for root, dirs, files in os.walk(pasta_dist):
        for nome in (*dirs, *files):
            try:
                os.chmod(os.path.join(root, nome), stat.S_IWRITE)
            except OSError:
                pass


def compilar_alvo(
    alvo_script: str,
    nome_saida: str,
    modo_onefile: bool = False,
    modo_console: bool = False,
    incluir_preferencias: bool = False,
) -> None:
    """Executa a compilacao de um alvo especifico via PyInstaller e prepara estrutura --onedir."""
    cmd = montar_comando_pyinstaller(
        alvo_script,
        nome_saida,
        modo_onefile=modo_onefile,
        modo_console=modo_console,
    )
    validar_comando_sem_binarios_terceiros(cmd)
    modo_flag = "--onefile" if modo_onefile else "--onedir"
    print(f"\n[BUILD] Iniciando compilacao (100% MIT, sem binarios GPL embutidos): {nome_saida} ({modo_flag})...")
    subprocess.run(cmd, check=True)
    print(f"[BUILD] Concluido com sucesso: {nome_saida}")

    if not modo_onefile:
        pasta_destino = os.path.join(DIRETORIO_RAIZ, "dist", nome_saida)
        if os.path.isdir(pasta_destino):
            montar_distribuicao_onedir(
                DIRETORIO_RAIZ,
                nome_saida=nome_saida,
                incluir_preferencias=incluir_preferencias,
            )


def main() -> None:
    parser = argparse.ArgumentParser(description="Automacao de Build do Tradutor de Legendas (.exe)")
    parser.add_argument(
        "--alvo",
        choices=["moderno", "classico", "cli", "todos"],
        default="todos",
        help="Qual versao compilar (moderno, classico, cli ou todos)",
    )
    parser.add_argument(
        "--onefile",
        action="store_true",
        help="Gera executavel unico .exe em vez da distribuicao padrao --onedir",
    )
    parser.add_argument(
        "--incluir-preferencias",
        action="store_true",
        help="Copia preferencias.json local para a pasta compilada (nunca copia .env)",
    )
    parser.add_argument(
        "--pacote-release",
        action="store_true",
        help="Empacota dist/ em .zip portatil limpo e gera SHA256SUMS.txt",
    )
    parser.add_argument(
        "--com-instalador",
        action="store_true",
        help="Compila instalador Windows via Inno Setup 6 e atualiza SHA256SUMS.txt",
    )
    args = parser.parse_args()

    desproteger_arquivos_dist(os.path.join(DIRETORIO_RAIZ, "dist"))
    alvos = []
    if args.alvo in ("moderno", "todos"):
        alvos.append(("TradutorLegendas26.py", "TradutorLegendas", False))
    if args.alvo in ("classico", "todos"):
        alvos.append(("TradutorLegendas26_Classico.py", "TradutorLegendas_Classico", False))
    if args.alvo == "cli":
        alvos.append(("TradutorLegendas26.py", "TradutorLegendas_CLI", True))

    for script, nome, modo_console in alvos:
        compilar_alvo(
            script,
            nome,
            modo_onefile=args.onefile,
            modo_console=modo_console,
            incluir_preferencias=args.incluir_preferencias,
        )

    if (args.pacote_release or args.com_instalador) and not args.onefile:
        zips, caminho_setup, caminho_sums = empacotar_release_completa(
            DIRETORIO_RAIZ,
            incluir_instalador=args.com_instalador,
        )
        for z in zips:
            print(f"[BUILD] Pacote portatil gerado: {z}")
        if caminho_setup:
            print(f"[BUILD] Instalador Inno Setup gerado: {caminho_setup}")
        print(f"[BUILD] Manifesto SHA-256 gravado em: {caminho_sums}")

    print("\n[BUILD] Processo de empacotamento finalizado! Verifique a pasta 'dist/'.")


if __name__ == "__main__":
    main()
