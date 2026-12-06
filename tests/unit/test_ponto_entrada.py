"""Testes do ponto de entrada da aplicação (TradutorLegendas26.py)."""

import os
import sys

sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), '../../')))


def test_main_restaura_tema_salvo_antes_de_criar_a_interface(mocker):
    """
    Regressão: o tema escolhido pelo usuário voltava sempre para 'escuro' ao reabrir o programa
    porque inicializar_tema() nunca era chamado antes da construção dos widgets.
    """
    import TradutorLegendas26 as ponto_entrada

    ordem = []
    view_falsa = mocker.MagicMock()

    def _criar_interface():
        ordem.append("interface")
        return view_falsa

    mocker.patch.object(
        ponto_entrada, "inicializar_tema", side_effect=lambda: ordem.append("tema")
    )
    mocker.patch.object(ponto_entrada, "OrquestradorTraducoes")
    mocker.patch.object(ponto_entrada, "ControladorApp")
    mocker.patch.object(ponto_entrada, "InterfaceGrafica", side_effect=_criar_interface)

    ponto_entrada.main()

    assert ordem == ["tema", "interface"]
    view_falsa.mainloop.assert_called_once()


def test_entrypoint_check_executa_sem_importar_tkinter(tmp_path):
    """Garante que invocar TradutorLegendas26.py --check nao carregue tkinter/customtkinter."""
    import subprocess

    raiz = os.path.abspath(os.path.join(os.path.dirname(__file__), "../../"))
    env = dict(os.environ)
    env["TRADUTOR_LOG_DIR"] = str(tmp_path / "logs")
    env["TRADUTOR_CACHE_DB"] = str(tmp_path / "cache.db")

    codigo = (
        "import runpy, sys\n"
        "sys.argv = ['TradutorLegendas26.py', '--check', '--json']\n"
        "try:\n"
        "    runpy.run_path('TradutorLegendas26.py', run_name='__main__')\n"
        "except SystemExit as exc:\n"
        "    assert exc.code == 0, f'exit={exc.code}'\n"
        "assert 'tkinter' not in sys.modules, 'tkinter foi importado em --check!'\n"
        "assert 'customtkinter' not in sys.modules, 'customtkinter foi importado em --check!'\n"
    )
    proc = subprocess.run(
        [sys.executable, "-B", "-c", codigo],
        cwd=raiz,
        env=env,
        capture_output=True,
        text=True,
        check=False,
    )
    assert proc.returncode == 0, f"stderr={proc.stderr}\nstdout={proc.stdout}"

