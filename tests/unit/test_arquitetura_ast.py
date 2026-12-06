"""Fitness Functions AST e testes de conformidade arquitetural e portas hexagonais."""
from __future__ import annotations

import ast
import importlib
import os
import subprocess
from pathlib import Path
from typing import Any

import pytest

from tradutor.cache import CacheTraducoes
from tradutor.config import GerenciadorConfig
from tradutor.contratos import (
    CacheTraducaoPort,
    EscudoTagsPort,
    InteracaoUsuarioPort,
    ManipuladorMidiaPort as ManipuladorMidiaLazyPort,
)
from tradutor.glossario import GerenciadorGlossario
from tradutor.glossario_port import (
    AdaptadorAniListGraphQL,
    AdaptadorMemoriaGlossario,
    BuscadorEntidadesPort,
)
from tradutor.manipulador_midia import (
    AdaptadorMkvToolNixFFmpeg,
    FakeManipuladorMidia,
    ManipuladorMidiaPort,
)


class _AdaptadorInteracaoFake:
    """Dublê mínimo completo que satisfaz InteracaoUsuarioPort em memória."""

    def log(self, mensagem: str) -> None:
        return None

    def progresso(self, atual: int, total: int) -> None:
        return None

    def confirmar_sobrescrita(self, nomes_arquivos: str) -> bool:
        return True

    def escolher_formato_saida(self, nome_arquivo: str, extensao: str) -> str:
        return "converter_mkv"

    def solicitar_dependencias(self) -> bool:
        return True

    def autorizar_whisper(self, nome_arquivo: str) -> bool:
        return True

    def ao_concluir(self) -> None:
        return None


def _raiz_tradutor() -> Path:
    return Path(__file__).resolve().parents[2] / "tradutor"


class TestConformidadePortasRuntimeCheckable:
    """Valida via AST todas as portas @runtime_checkable e suas implementações concretas."""

    PORTAS_ESPERADAS = {
        "EscudoTagsPort",
        "CacheTraducaoPort",
        "InteracaoUsuarioPort",
        "BuscadorEntidadesPort",
        "ManipuladorMidiaPort",
    }

    def test_todas_as_portas_protocol_sao_runtime_checkable(self) -> None:
        raiz = _raiz_tradutor()
        protocolos_descobertos: set[str] = set()

        for arq in sorted(raiz.rglob("*.py")):
            arvore = ast.parse(arq.read_text(encoding="utf-8"), filename=str(arq))
            rel = arq.relative_to(raiz.parent).with_suffix("")
            nome_modulo = ".".join(rel.parts)
            modulo = importlib.import_module(nome_modulo)

            for no in arvore.body:
                if not isinstance(no, ast.ClassDef):
                    continue
                bases = {ast.unparse(b) for b in no.bases}
                if any(b == "Protocol" or b.endswith(".Protocol") for b in bases):
                    protocolos_descobertos.add(no.name)
                    proto_cls = getattr(modulo, no.name)
                    assert getattr(proto_cls, "_is_runtime_protocol", False) is True, (
                        f"Porta {no.name} em {arq.name} deve ser decorada com @runtime_checkable"
                    )

        assert protocolos_descobertos == self.PORTAS_ESPERADAS, (
            f"Portas descobertas divergem do esperado: "
            f"faltando={self.PORTAS_ESPERADAS - protocolos_descobertos}, "
            f"extras={protocolos_descobertos - self.PORTAS_ESPERADAS}"
        )

    def test_adaptadores_e_fakes_implementam_as_5_portas(self, tmp_path: Path) -> None:
        assert ManipuladorMidiaLazyPort is ManipuladorMidiaPort

        glossario = GerenciadorGlossario(filepath=str(tmp_path / "glossario_ast.txt"))
        cache = CacheTraducoes(db_path=str(tmp_path / "cache_ast.db"))
        interacao = _AdaptadorInteracaoFake()
        buscador_anilist = AdaptadorAniListGraphQL()
        buscador_memoria = AdaptadorMemoriaGlossario(["Goku"])
        midia_real = AdaptadorMkvToolNixFFmpeg()
        midia_fake = FakeManipuladorMidia()

        pares: list[tuple[type[Any], Any]] = [
            (EscudoTagsPort, glossario),
            (CacheTraducaoPort, cache),
            (InteracaoUsuarioPort, interacao),
            (BuscadorEntidadesPort, buscador_anilist),
            (BuscadorEntidadesPort, buscador_memoria),
            (ManipuladorMidiaPort, midia_real),
            (ManipuladorMidiaPort, midia_fake),
        ]
        for porta, instancia in pares:
            assert isinstance(instancia, porta), (
                f"{type(instancia).__name__} não satisfaz a porta {porta.__name__}"
            )


class TestIsolamentoArquiteturalAst:
    """Garante via AST o isolamento entre UI, infraestrutura de sistema e núcleo não-GUI."""

    TOOLKITS_GUI_PROIBIDOS = {"tkinter", "_tkinter", "customtkinter", "tkinterdnd2"}

    @staticmethod
    def _coletar_imports(arvore: ast.AST) -> list[str]:
        modulos: list[str] = []
        for no in ast.walk(arvore):
            if isinstance(no, ast.Import):
                for alias in no.names:
                    modulos.append(alias.name)
            elif isinstance(no, ast.ImportFrom):
                prefixo = "." * no.level + (no.module or "")
                modulos.append(prefixo)
                for alias in no.names:
                    modulos.append(f"{prefixo}:{alias.name}")
        return modulos

    @classmethod
    def _validar_sem_subprocess(cls, arvore: ast.AST, rel_path: str) -> None:
        for mod in cls._coletar_imports(arvore):
            topo = mod.split(":")[0].lstrip(".").split(".")[0]
            if topo == "subprocess":
                pytest.fail(f"Violação de fronteira na UI ({rel_path}): import proibido '{mod}'")

    @classmethod
    def _validar_sem_toolkit_gui(cls, arvore: ast.AST, rel_path: str) -> None:
        for mod in cls._coletar_imports(arvore):
            topo = mod.split(":")[0].lstrip(".").split(".")[0]
            if topo in cls.TOOLKITS_GUI_PROIBIDOS:
                pytest.fail(f"Violação de isolamento não-GUI ({rel_path}): import '{mod}'")

    @pytest.mark.parametrize(
        "codigo_proibido",
        [
            "import subprocess\n",
            "import subprocess as sp\n",
            "from subprocess import Popen\n",
            "from subprocess import *\n",
        ],
    )
    def test_guarda_subprocess_detecta_variantes(self, codigo_proibido: str) -> None:
        arvore = ast.parse(codigo_proibido, filename="<amostra>")
        with pytest.raises(pytest.fail.Exception):
            self._validar_sem_subprocess(arvore, "<amostra>")

    def test_ui_nao_importa_subprocess(self) -> None:
        pasta_ui = _raiz_tradutor() / "ui"
        for arq in sorted(pasta_ui.rglob("*.py")):
            arvore = ast.parse(arq.read_text(encoding="utf-8"), filename=str(arq))
            self._validar_sem_subprocess(arvore, str(arq.relative_to(_raiz_tradutor())))

    @pytest.mark.parametrize(
        "codigo_proibido",
        [
            "import tkinter\n",
            "from tkinter import filedialog\n",
            "import customtkinter as ctk\n",
            "from tkinterdnd2 import TkinterDnD\n",
        ],
    )
    def test_guarda_gui_detecta_variantes(self, codigo_proibido: str) -> None:
        arvore = ast.parse(codigo_proibido, filename="<amostra>")
        with pytest.raises(pytest.fail.Exception):
            self._validar_sem_toolkit_gui(arvore, "<amostra>")

    def test_camadas_nucleo_motores_e_presenters_nao_importam_toolkits_gui(self) -> None:
        raiz = _raiz_tradutor()
        alvos = [
            *sorted((raiz / "estrategias").rglob("*.py")),
            *sorted((raiz / "midia").rglob("*.py")),
            *sorted((raiz / "tradutores").rglob("*.py")),
            *sorted((raiz / "transcritores").rglob("*.py")),
            *(
                arq
                for arq in sorted(raiz.glob("*.py"))
                if arq.name not in ("interface.py", "interface_classica.py")
            ),
            raiz / "ui" / "gerenciador_fila.py",
            raiz / "ui" / "whisper_gpu_presenter.py",
            raiz / "ui" / "dependencias_presenter.py",
            raiz / "ui" / "tema_presenter.py",
            raiz / "ui" / "grimorio_presenter.py",
            raiz / "ui" / "sincronizador_thread.py",
        ]

        for arq in alvos:
            arvore = ast.parse(arq.read_text(encoding="utf-8"), filename=str(arq))
            self._validar_sem_toolkit_gui(arvore, str(arq.relative_to(raiz)))

    def test_todo_presenter_da_ui_e_zero_gui(self) -> None:
        raiz = _raiz_tradutor()
        presenters = sorted((raiz / "ui").rglob("*_presenter.py"))
        nomes = {arq.name for arq in presenters}
        assert {
            "whisper_gpu_presenter.py",
            "dependencias_presenter.py",
            "tema_presenter.py",
            "grimorio_presenter.py",
        } <= nomes
        for arq in presenters:
            arvore = ast.parse(arq.read_text(encoding="utf-8"), filename=str(arq))
            self._validar_sem_toolkit_gui(arvore, str(arq.relative_to(raiz)))
            for mod in self._coletar_imports(arvore):
                alvo = mod.split(":")[0]
                assert not alvo.endswith(("tema", "interface")), (
                    f"Presenter {arq.name} nao deve importar modulos acoplados a GUI: '{mod}'"
                )

    def test_abrir_pasta_no_sistema_delega_e_faz_fallback(self, tmp_path: Path, mocker) -> None:
        inexistente = str(tmp_path / "nao_existe")
        assert GerenciadorConfig.abrir_pasta_no_sistema(inexistente) is False

        pasta_valida = str(tmp_path / "glossarios")
        os.makedirs(pasta_valida, exist_ok=True)

        mocker.patch("tradutor.config.os.name", "nt")
        mock_startfile = mocker.patch("tradutor.config.os.startfile", create=True)
        mock_popen = mocker.patch("tradutor.config.subprocess.Popen")

        assert GerenciadorConfig.abrir_pasta_no_sistema(pasta_valida) is True
        mock_startfile.assert_called_once_with(pasta_valida)
        mock_popen.assert_not_called()

        mock_startfile.side_effect = OSError("Falha startfile")
        assert GerenciadorConfig.abrir_pasta_no_sistema(pasta_valida) is True
        mock_popen.assert_called_once_with(
            ["explorer", pasta_valida],
            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
        )
