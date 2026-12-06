"""Staging validado por SHA-256, ZipSlip guard e aplicacao --onedir com backup .bak e rollback."""
from __future__ import annotations

import hashlib
import hmac
import os
import shutil
import subprocess
import tempfile
import zipfile
from collections.abc import Callable
from dataclasses import dataclass
from pathlib import Path
from typing import Any
from urllib.parse import urlparse

import requests

HOSTS_GITHUB_PERMITIDOS = frozenset({
    "github.com",
    "api.github.com",
    "objects.githubusercontent.com",
    "release-assets.githubusercontent.com",
})


class ErroAtualizacao(RuntimeError):
    """Erro irrecuperavel de download, validacao SHA-256, estrutura --onedir ou aplicacao."""


@dataclass(frozen=True, slots=True)
class PlanoAtualizacaoOnedir:
    """Descreve o pacote --onedir baixado, verificado por SHA-256 e pronto para aplicar."""

    versao_destino: str
    diretorio_app: str
    diretorio_staging: str
    diretorio_extraido: str
    caminho_zip: str
    sha256_validado: str
    nome_executavel: str = "TradutorLegendas.exe"


def validar_url_github_https(url: str) -> None:
    """Exige protocolo HTTPS e dominio oficial do GitHub para evitar redirecionamentos inseguros."""
    bruta = str(url or "").strip()
    parsed = urlparse(bruta)
    host = (parsed.hostname or "").lower()
    if parsed.scheme.lower() != "https" or host not in HOSTS_GITHUB_PERMITIDOS:
        raise ErroAtualizacao(f"URL de atualizacao nao confiavel bloqueada: {bruta}")


def calcular_sha256_arquivo(caminho: str, chunk_size: int = 65536) -> str:
    """Calcula digest hexadecimal SHA-256 em streaming para evitar alto consumo de RAM."""
    digest = hashlib.sha256()
    with open(caminho, "rb") as arq:
        while pedaco := arq.read(chunk_size):
            digest.update(pedaco)
    return digest.hexdigest().lower()


def verificar_sha256(caminho: str, sha256_esperado: str) -> bool:
    """Compara o SHA-256 real do arquivo contra o hash esperado em tempo constante."""
    esperado = str(sha256_esperado or "").strip().lower()
    if esperado.startswith("sha256:"):
        esperado = esperado.split(":", 1)[1].strip()
    if len(esperado) != 64 or not all(c in "0123456789abcdef" for c in esperado):
        return False
    return hmac.compare_digest(calcular_sha256_arquivo(caminho), esperado)


def parsear_sha256sums(conteudo: str) -> dict[str, str]:
    """Interpreta arquivos SHA256SUMS.txt (<hash>  <arquivo> ou <hash> *<arquivo>)."""
    mapa: dict[str, str] = {}
    for linha in str(conteudo or "").splitlines():
        limpa = linha.strip()
        if not limpa or limpa.startswith("#"):
            continue
        partes = limpa.split(None, 1)
        if len(partes) != 2:
            continue
        digest, nome = partes[0].strip().lower(), partes[1].strip().lstrip("*").strip()
        nome_base = os.path.basename(nome)
        if len(digest) == 64 and all(c in "0123456789abcdef" for c in digest) and nome_base:
            mapa[nome_base.lower()] = digest
    return mapa


def extrair_zip_seguro(caminho_zip: str, pasta_destino: str) -> None:
    """Extrai um arquivo ZIP bloqueando ataques de path traversal (ZipSlip)."""
    destino_resolvido = Path(pasta_destino).resolve()
    destino_resolvido.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(caminho_zip, "r") as zf:
        for membro in zf.infolist():
            alvo = (destino_resolvido / membro.filename).resolve()
            if destino_resolvido not in alvo.parents and alvo != destino_resolvido:
                raise ErroAtualizacao(f"Entrada zip maliciosa detectada (ZipSlip): {membro.filename}")
        zf.extractall(destino_resolvido)


def _achatar_pasta_unica(pasta_raiz: str, nome_exe: str) -> str:
    if os.path.isfile(os.path.join(pasta_raiz, nome_exe)):
        return pasta_raiz
    subdirs = [d for d in os.listdir(pasta_raiz) if os.path.isdir(os.path.join(pasta_raiz, d))]
    if len(subdirs) == 1:
        sub = os.path.join(pasta_raiz, subdirs[0])
        if os.path.isfile(os.path.join(sub, nome_exe)):
            return sub
    return pasta_raiz


def _remover_caminho(caminho: str) -> None:
    if os.path.isdir(caminho) and not os.path.islink(caminho):
        shutil.rmtree(caminho, ignore_errors=True)
    elif os.path.exists(caminho):
        try:
            os.remove(caminho)
        except OSError:
            pass


def _mesclar_sem_sobrescrever(origem_dir: str, destino_dir: str) -> None:
    """Copia apenas arquivos novos (ex.: novos glossarios ou bin/LEIA-ME.txt) preservando os do usuario."""
    if not os.path.isdir(origem_dir):
        return
    os.makedirs(destino_dir, exist_ok=True)
    for raiz, dirs, files in os.walk(origem_dir):
        rel = os.path.relpath(raiz, origem_dir)
        alvo_dir = destino_dir if rel == "." else os.path.join(destino_dir, rel)
        os.makedirs(alvo_dir, exist_ok=True)
        for d in dirs:
            os.makedirs(os.path.join(alvo_dir, d), exist_ok=True)
        for arq in files:
            alvo_arq = os.path.join(alvo_dir, arq)
            if not os.path.exists(alvo_arq):
                shutil.copy2(os.path.join(raiz, arq), alvo_arq)


class AplicadorAtualizacaoOnedir:
    """Baixa, valida SHA-256 e aplica atualizacoes --onedir com backup .bak e rollback."""

    CHUNK_SIZE = 65536
    TIMEOUT_PADRAO = 30

    def __init__(self, sessao: Any = None, timeout_segundos: int = TIMEOUT_PADRAO) -> None:
        self._sessao = sessao or requests.Session()
        self._timeout = timeout_segundos

    @staticmethod
    def verificar_permissao_escrita(diretorio: str) -> bool:
        """Confirma que o processo pode criar e remover arquivos no diretorio da aplicacao."""
        if not diretorio or not os.path.isdir(diretorio):
            return False
        sonda = os.path.join(diretorio, f".tdl_write_test_{os.getpid()}.tmp")
        try:
            with open(sonda, "w", encoding="utf-8") as arq:
                arq.write("ok")
            os.remove(sonda)
            return True
        except OSError:
            return False

    def _baixar_zip(
        self,
        url: str,
        destino: str,
        ao_progredir: Callable[[float], None] | None,
        cancelado: Callable[[], bool] | None,
    ) -> None:
        validar_url_github_https(url)
        caminho_part = f"{destino}.part"
        headers = {"User-Agent": "TradutorDeLegendas-Updater"}
        with self._sessao.get(url, headers=headers, stream=True, timeout=self._timeout) as resp:
            status = int(getattr(resp, "status_code", 200))
            if status >= 400:
                raise ErroAtualizacao(f"HTTP {status} ao baixar pacote de atualizacao.")
            total = int(resp.headers.get("content-length", 0))
            baixado = 0
            with open(caminho_part, "wb") as arq:
                for pedaco in resp.iter_content(chunk_size=self.CHUNK_SIZE):
                    if cancelado and cancelado():
                        raise InterruptedError("Atualizacao cancelada pelo usuario.")
                    if pedaco:
                        arq.write(pedaco)
                        baixado += len(pedaco)
                        if ao_progredir and total > 0:
                            ao_progredir(min(0.8, (baixado / total) * 0.8))
        os.replace(caminho_part, destino)

    def preparar_atualizacao(
        self,
        url_asset: str,
        sha256_esperado: str,
        versao_destino: str,
        diretorio_app: str,
        nome_executavel: str = "TradutorLegendas.exe",
        ao_progredir: Callable[[float], None] | None = None,
        cancelado: Callable[[], bool] | None = None,
    ) -> PlanoAtualizacaoOnedir:
        """Baixa o .zip em staging, valida SHA-256 obrigatorio e inspeciona layout --onedir."""
        if not sha256_esperado or len(sha256_esperado.strip().removeprefix("sha256:")) != 64:
            raise ErroAtualizacao("Atualizacao abortada: hash SHA-256 ausente ou invalido.")
        if not self.verificar_permissao_escrita(diretorio_app):
            raise ErroAtualizacao("Permissao de escrita insuficiente na pasta da aplicacao.")

        staging = tempfile.mkdtemp(prefix=f"tdl_update_{versao_destino.lstrip('vV')}_")
        caminho_zip = os.path.join(staging, f"update-{versao_destino.lstrip('vV')}.zip")
        try:
            self._baixar_zip(url_asset, caminho_zip, ao_progredir, cancelado)
            if not verificar_sha256(caminho_zip, sha256_esperado):
                raise ErroAtualizacao("Falha na verificacao de integridade SHA-256 do download.")
            pasta_bruta = os.path.join(staging, "extraido")
            extrair_zip_seguro(caminho_zip, pasta_bruta)
            pasta_extraida = _achatar_pasta_unica(pasta_bruta, nome_executavel)
            exe_novo = os.path.join(pasta_extraida, nome_executavel)
            internal_novo = os.path.join(pasta_extraida, "_internal")
            if not (os.path.isfile(exe_novo) and os.path.isdir(internal_novo)):
                raise ErroAtualizacao(f"Pacote invalido: {nome_executavel} ou _internal/ ausentes.")
        except BaseException:
            shutil.rmtree(staging, ignore_errors=True)
            raise

        if ao_progredir:
            ao_progredir(1.0)
        sha_limpo = sha256_esperado.strip().lower().removeprefix("sha256:")
        return PlanoAtualizacaoOnedir(
            versao_destino=versao_destino,
            diretorio_app=os.path.abspath(diretorio_app),
            diretorio_staging=staging,
            diretorio_extraido=pasta_extraida,
            caminho_zip=caminho_zip,
            sha256_validado=sha_limpo,
            nome_executavel=nome_executavel,
        )

    @staticmethod
    def _copiar_novos_artefatos(src: str, app: str, nome_exe: str) -> None:
        shutil.copy2(os.path.join(src, nome_exe), os.path.join(app, nome_exe))
        shutil.copytree(os.path.join(src, "_internal"), os.path.join(app, "_internal"))
        lic_src = os.path.join(src, "LICENSES")
        if os.path.isdir(lic_src):
            shutil.copytree(lic_src, os.path.join(app, "LICENSES"))
        env_ex = os.path.join(src, ".env.example")
        if os.path.isfile(env_ex):
            shutil.copy2(env_ex, os.path.join(app, ".env.example"))
        gloss_global_src = os.path.join(src, "glossario.txt")
        gloss_global_dst = os.path.join(app, "glossario.txt")
        if os.path.isfile(gloss_global_src) and not os.path.exists(gloss_global_dst):
            shutil.copy2(gloss_global_src, gloss_global_dst)
        _mesclar_sem_sobrescrever(os.path.join(src, "glossarios"), os.path.join(app, "glossarios"))
        _mesclar_sem_sobrescrever(os.path.join(src, "bin"), os.path.join(app, "bin"))

    @classmethod
    def aplicar_em_diretorio(cls, plano: PlanoAtualizacaoOnedir) -> None:
        """Aplica o pacote --onedir com backup .bak, rollback transacional e preservacao de dados."""
        app = plano.diretorio_app
        alvos_gerenciados = (plano.nome_executavel, "_internal", "LICENSES")
        backups_criados: list[tuple[str, str]] = []

        for nome in alvos_gerenciados:
            _remover_caminho(os.path.join(app, f"{nome}.bak"))

        try:
            for nome in alvos_gerenciados:
                atual = os.path.join(app, nome)
                if os.path.exists(atual):
                    bak = os.path.join(app, f"{nome}.bak")
                    os.replace(atual, bak)
                    backups_criados.append((atual, bak))

            cls._copiar_novos_artefatos(plano.diretorio_extraido, app, plano.nome_executavel)
        except Exception as exc:
            for nome in alvos_gerenciados:
                _remover_caminho(os.path.join(app, nome))
            for atual, bak in reversed(backups_criados):
                if os.path.exists(bak):
                    os.replace(bak, atual)
            raise ErroAtualizacao(f"Falha ao aplicar atualizacao; rollback executado: {exc}") from exc

        for _, bak in backups_criados:
            _remover_caminho(bak)
        _remover_caminho(plano.diretorio_staging)

    @staticmethod
    def gerar_script_substituicao(plano: PlanoAtualizacaoOnedir, pid_atual: int) -> str:
        """Gera script .cmd desacoplado com espera de PID, backup .bak, rollback e preservacao."""
        app_dir = os.path.abspath(plano.diretorio_app)
        src_dir = os.path.abspath(plano.diretorio_extraido)
        staging = os.path.abspath(plano.diretorio_staging)
        exe = plano.nome_executavel
        caminho_cmd = os.path.join(staging, "aplicar_atualizacao.cmd")

        linhas = [
            "@echo off",
            "setlocal",
            f'set "APP_DIR={app_dir}"',
            f'set "SRC_DIR={src_dir}"',
            f'set "STAGING_DIR={staging}"',
            f'set "EXE_NAME={exe}"',
            f'set "TARGET_PID={int(pid_atual)}"',
            "set /a TRIES=0",
            ":wait_pid",
            'tasklist /FI "PID eq %TARGET_PID%" 2>nul | find "%TARGET_PID%" >nul',
            "if errorlevel 1 goto :apply_update",
            "set /a TRIES+=1",
            "if %TRIES% GEQ 30 exit /b 1",
            "timeout /t 1 /nobreak >nul",
            "goto :wait_pid",
            "",
            ":apply_update",
            'if exist "%APP_DIR%\\%EXE_NAME%.bak" del /f /q "%APP_DIR%\\%EXE_NAME%.bak" >nul 2>&1',
            'if exist "%APP_DIR%\\_internal.bak" rmdir /s /q "%APP_DIR%\\_internal.bak" >nul 2>&1',
            'if exist "%APP_DIR%\\%EXE_NAME%" move /y "%APP_DIR%\\%EXE_NAME%" "%APP_DIR%\\%EXE_NAME%.bak" >nul || goto :rollback',
            'if exist "%APP_DIR%\\_internal" move /y "%APP_DIR%\\_internal" "%APP_DIR%\\_internal.bak" >nul || goto :rollback',
            'copy /y "%SRC_DIR%\\%EXE_NAME%" "%APP_DIR%\\%EXE_NAME%" >nul || goto :rollback',
            'xcopy /e /i /y /q "%SRC_DIR%\\_internal" "%APP_DIR%\\_internal" >nul || goto :rollback',
            'if exist "%SRC_DIR%\\LICENSES" xcopy /e /i /y /q "%SRC_DIR%\\LICENSES" "%APP_DIR%\\LICENSES" >nul',
            'if exist "%SRC_DIR%\\.env.example" copy /y "%SRC_DIR%\\.env.example" "%APP_DIR%\\.env.example" >nul',
            'if not exist "%APP_DIR%\\glossario.txt" if exist "%SRC_DIR%\\glossario.txt" copy /y "%SRC_DIR%\\glossario.txt" "%APP_DIR%\\glossario.txt" >nul',
            'if not exist "%APP_DIR%\\glossarios" mkdir "%APP_DIR%\\glossarios" >nul 2>&1',
            'if not exist "%APP_DIR%\\bin" mkdir "%APP_DIR%\\bin" >nul 2>&1',
            "",
            'del /f /q "%APP_DIR%\\%EXE_NAME%.bak" >nul 2>&1',
            'rmdir /s /q "%APP_DIR%\\_internal.bak" >nul 2>&1',
            'start "" "%APP_DIR%\\%EXE_NAME%"',
            'rmdir /s /q "%STAGING_DIR%" >nul 2>&1',
            "exit /b 0",
            "",
            ":rollback",
            'if exist "%APP_DIR%\\%EXE_NAME%" del /f /q "%APP_DIR%\\%EXE_NAME%" >nul 2>&1',
            'if exist "%APP_DIR%\\_internal" rmdir /s /q "%APP_DIR%\\_internal" >nul 2>&1',
            'if exist "%APP_DIR%\\%EXE_NAME%.bak" move /y "%APP_DIR%\\%EXE_NAME%.bak" "%APP_DIR%\\%EXE_NAME%" >nul 2>&1',
            'if exist "%APP_DIR%\\_internal.bak" move /y "%APP_DIR%\\_internal.bak" "%APP_DIR%\\_internal" >nul 2>&1',
            "exit /b 1",
        ]
        with open(caminho_cmd, "w", encoding="utf-8") as arq:
            arq.write("\r\n".join(linhas) + "\r\n")
        return caminho_cmd

    @staticmethod
    def disparar_script_substituicao(caminho_script: str) -> bool:
        """Dispara o helper .cmd em processo desacoplado sem janela de terminal."""
        flags = 0
        if os.name == "nt":
            flags = getattr(subprocess, "CREATE_NO_WINDOW", 0) | getattr(
                subprocess, "DETACHED_PROCESS", 0
            )
        subprocess.Popen(
            ["cmd.exe", "/c", caminho_script],
            creationflags=flags,
            close_fds=True,
        )
        return True
