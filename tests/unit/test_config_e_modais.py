"""Testes unitários para Preferências de Usuário, i18n, Temas e lógica de dados do Grimório."""

import os
import subprocess
import sys

import pytest

sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), '../../')))

from tradutor.config import GerenciadorConfig
from tradutor.config_usuario import PreferenciasUsuario
from tradutor.i18n import I18n
from tradutor.ui.tema import TEMAS, definir_tema, obter_tema_ativo


@pytest.fixture(scope="module")
def app_interface():
    """Instância compartilhada de InterfaceGrafica para os testes do módulo."""
    import tradutor.interface as mod_interface
    from tradutor.interface import InterfaceGrafica

    original_dnd = mod_interface.HAS_DND
    mod_interface.HAS_DND = False
    I18n.definir_idioma("pt-br")
    definir_tema("escuro")
    app = InterfaceGrafica()
    try:
        yield app
    finally:
        try:
            app.update_idletasks()
            app.destroy()
        except Exception:
            pass
        mod_interface.HAS_DND = original_dnd


def test_preferencias_usuario_padrao_e_modificacao(tmp_path):
    """Garante que as preferencias carregam padroes e persistem novos valores."""
    arquivo_temp = str(tmp_path / "pref_teste.json")
    PreferenciasUsuario.ARQUIVO_PREFERENCIAS = arquivo_temp
    PreferenciasUsuario._dados = None

    dados = PreferenciasUsuario.carregar()
    assert dados["idioma_app"] == "pt-br"
    assert dados["tema"] == "escuro"
    assert dados["tocar_som"] is True

    PreferenciasUsuario.definir("tema", "ms_dos")
    assert PreferenciasUsuario.obter("tema") == "ms_dos"
    assert os.path.exists(arquivo_temp)

    # Recarrega do arquivo
    PreferenciasUsuario._dados = None
    assert PreferenciasUsuario.obter("tema") == "ms_dos"


def test_i18n_traducoes_e_fallback():
    """Valida dicionarios de traducao e fallback seguro para chaves ausentes."""
    I18n.definir_idioma("en")
    assert I18n.t("btn_grimorio") == "Grimoire"
    assert I18n.t("btn_config") == "Settings"

    I18n.definir_idioma("es")
    assert I18n.t("btn_grimorio") == "Grimorio"

    I18n.definir_idioma("ja")
    assert I18n.t("btn_grimorio") == "魔導書"

    I18n.definir_idioma("zh-cn")
    assert I18n.t("btn_grimorio") == "魔导书"
    assert I18n.t("btn_config") == "设置"

    I18n.definir_idioma("pt-br")
    assert I18n.t("btn_grimorio") == "Grimório"

    # Chave inexistente deve retornar a propria chave
    assert I18n.t("chave_inexistente_123") == "chave_inexistente_123"


def test_locales_sem_chaves_duplicadas():
    """Garante que nenhum arquivo JSON de idioma possui chaves duplicadas."""
    import json

    pasta_locales = I18n._diretorio_locales
    for codigo in I18n.IDIOMAS_SUPORTADOS:
        caminho = os.path.join(pasta_locales, f"{codigo}.json")
        chaves_vistas = set()
        duplicadas = []

        def _verificar_pares(pares, vistas=chaves_vistas, dups=duplicadas):
            for k, _v in pares:
                if k in vistas:
                    dups.append(k)
                vistas.add(k)
            return dict(pares)

        with open(caminho, encoding="utf-8") as f:
            json.load(f, object_pairs_hook=_verificar_pares)

        assert not duplicadas, f"Chaves duplicadas em {codigo}.json: {duplicadas}"


@pytest.mark.parametrize("codigo_idioma", ["en", "es", "ja", "zh-cn"])
def test_contrato_paridade_chaves_e_placeholders_locales(codigo_idioma):
    """Garante paridade de chaves, textos nao vazios e mesmos placeholders {n} contra pt-br."""
    import json
    import re

    padrao_placeholder = re.compile(r"\{[^}]+\}")
    pasta_locales = I18n._diretorio_locales

    with open(os.path.join(pasta_locales, "pt-br.json"), encoding="utf-8") as f:
        base_pt = json.load(f)

    with open(os.path.join(pasta_locales, f"{codigo_idioma}.json"), encoding="utf-8") as f:
        alvo = json.load(f)

    chaves_pt = set(base_pt.keys())
    chaves_alvo = set(alvo.keys())

    faltando = sorted(chaves_pt - chaves_alvo)
    sobrando = sorted(chaves_alvo - chaves_pt)
    assert not faltando, f"[{codigo_idioma}] Chaves ausentes em relacao ao pt-br: {faltando}"
    assert not sobrando, f"[{codigo_idioma}] Chaves extras nao presentes no pt-br: {sobrando}"

    for chave, texto_pt in base_pt.items():
        texto_alvo = alvo[chave]
        assert isinstance(texto_alvo, str) and texto_alvo.strip(), (
            f"[{codigo_idioma}] Traducao vazia para a chave '{chave}'"
        )
        placeholders_pt = sorted(padrao_placeholder.findall(texto_pt))
        placeholders_alvo = sorted(padrao_placeholder.findall(texto_alvo))
        assert placeholders_alvo == placeholders_pt, (
            f"[{codigo_idioma}] Placeholders divergentes na chave '{chave}': "
            f"esperado {placeholders_pt}, obtido {placeholders_alvo}"
        )


def test_alternancia_de_temas():
    """Verifica que a alternancia entre os 4 temas atualiza a paleta ativa."""
    for nome_tema in ["escuro", "claro", "alto_contraste", "ms_dos"]:
        paleta = definir_tema(nome_tema)
        assert obter_tema_ativo() == nome_tema
        assert paleta["bg_janela"] == TEMAS[nome_tema]["bg_janela"]


def test_leitura_glossarios_grimorio():
    """Verifica se os arquivos da pasta glossarios/ sao acessiveis e legiveis."""
    pasta = GerenciadorConfig.DIRETORIO_GLOSSARIOS
    assert os.path.exists(pasta)

    arquivos = [f for f in os.listdir(pasta) if f.endswith(".txt")]
    assert len(arquivos) >= 10, "Esperado ao menos 10 arquivos de glossario de animes."

    caminho_primeiro = os.path.join(pasta, arquivos[0])
    with open(caminho_primeiro, encoding="utf-8") as f:
        linhas = [linha.strip() for linha in f if linha.strip()]
    assert len(linhas) > 0, "O arquivo de glossario nao deve estar vazio."


def test_regressao_grimorio_no_exe_cria_pasta_copia_meipass_e_abre_explorer(tmp_path, mocker):
    """
    Reproduz o bug do .exe (--onefile): quando o usuario abre o Grimorio ou clica em
    'Abrir Pasta no Explorer' em uma pasta onde 'glossarios/' e 'glossario.txt' ainda
    nao existem no DIRETORIO_EXECUCAO, o sistema deve criar a pasta, copiar os arquivos
    empacotados em DIRETORIO_RECURSOS (_MEIPASS) e abrir a pasta no Explorer.
    """
    from tradutor.ui.modal_grimorio import ModalGrimorio

    dir_exec = tmp_path / "exec_novo"
    dir_meipass = tmp_path / "meipass_bundle"
    dir_exec.mkdir()
    (dir_meipass / "glossarios").mkdir(parents=True)

    (dir_meipass / "glossario.txt").write_text("Sanji\nZoro\n", encoding="utf-8")
    (dir_meipass / "glossarios" / "Bleach.txt").write_text("Ichigo\nRukia\n", encoding="utf-8")
    (dir_meipass / "glossarios" / "LEIA_ME.txt").write_text("Instrucoes\n", encoding="utf-8")

    arq_global_exec = str(dir_exec / "glossario.txt")
    pasta_gloss_exec = str(dir_exec / "glossarios")

    mocker.patch.object(GerenciadorConfig, "DIRETORIO_EXECUCAO", str(dir_exec))
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_RECURSOS", str(dir_meipass))
    mocker.patch.object(GerenciadorConfig, "ARQUIVO_GLOSSARIO_PADRAO", arq_global_exec)
    mocker.patch.object(GerenciadorConfig, "DIRETORIO_GLOSSARIOS", pasta_gloss_exec)

    mock_startfile = mocker.patch("tradutor.config.os.startfile", create=True)

    # Instancia sem criar janela Tk completa para testar a logica do ModalGrimorio isoladamente
    modal = ModalGrimorio.__new__(ModalGrimorio)
    modal._glossarios = {}
    modal._anime_selecionado = None
    modal._carregar_dados_glossarios()

    assert os.path.isdir(pasta_gloss_exec), "A pasta glossarios/ deveria ter sido criada no DIRETORIO_EXECUCAO!"
    assert os.path.isfile(arq_global_exec), "O arquivo glossario.txt deveria ter sido copiado para DIRETORIO_EXECUCAO!"
    assert "Bleach" in modal._glossarios
    assert modal._glossarios["Bleach"]["termos"] == ["Ichigo", "Rukia"]
    assert "LEIA_ME" not in modal._glossarios

    # Mesmo se o usuario apagar a pasta manualmente antes de clicar no botao, o botao deve recria-la e abrir
    import shutil
    shutil.rmtree(pasta_gloss_exec)
    assert not os.path.exists(pasta_gloss_exec)

    modal._abrir_pasta_explorer()
    assert os.path.isdir(pasta_gloss_exec)
    mock_startfile.assert_called_once_with(pasta_gloss_exec)


def test_propagacao_tema_e_idioma_interface(app_interface):
    """Garante que a propagacao de tema e a mudanca de idioma ocorrem sem falhas."""
    app = app_interface
    app.files = []
    app._sincronizar_fila()

    # 1. Testa temas
    for tema in ["claro", "alto_contraste", "ms_dos", "escuro"]:
        definir_tema(tema)
        app._aplicar_novo_tema(tema)

    # 2. Testa mudanca de idioma para ingles
    I18n.definir_idioma("en")
    app._aplicar_novo_idioma("en")
    assert "Tradutor Subtitle Translator" in app.title()
    assert "Subtitles" in app.header.lbl_sub.cget("text")
    assert "TRANSLATION PARAMETERS" in app.sidebar.lbl_secao.cget("text")
    assert "Portuguese (pt)" in app.sidebar.combo_lang_dest.get()
    assert "Auto (auto)" in app.sidebar.combo_lang.get()
    assert "Processing Queue (0 files)" in app.fila.lbl_titulo.cget("text")
    assert app.fila.lbl_col_tipo.cget("text") == "FMT"
    assert app.fila.lbl_col_nome.cget("text") == "FILE"
    assert app.fila.lbl_col_alvo.cget("text") == "TARGET"
    assert "START TRANSLATION" in app.footer.btn_run.cget("text")

    # 3. Testa mudanca de idioma de volta para portugues
    I18n.definir_idioma("pt-br")
    app._aplicar_novo_idioma("pt-br")
    assert "Tradutor de Legendas" in app.title()
    assert "Legendas" in app.header.lbl_sub.cget("text")
    assert "PARÂMETROS DE TRADUÇÃO" in app.sidebar.lbl_secao.cget("text")
    assert "Português (pt)" in app.sidebar.combo_lang_dest.get()
    assert "Automático (auto)" in app.sidebar.combo_lang.get()
    assert "Fila de Processamento (0 arquivos)" in app.fila.lbl_titulo.cget("text")
    assert app.fila.lbl_col_tipo.cget("text") == "FMT"
    assert app.fila.lbl_col_nome.cget("text") == "ARQUIVO"
    assert app.fila.lbl_col_alvo.cget("text") == "DESTINO"
    assert "INICIAR TRADUÇÃO" in app.footer.btn_run.cget("text")


def test_header_redefinir_textos_mantem_consistencia_com_inicializacao(app_interface):
    """Garante que redefinir_textos() no HeaderView nao injeta prefixos inexistentes na criacao."""
    app = app_interface
    I18n.definir_idioma("pt-br")
    app._aplicar_novo_idioma("pt-br")
    texto_inicial_tema = app.header.btn_tema.cget("text")
    texto_inicial_grimorio = app.header.btn_grimorio.cget("text")
    app.header.redefinir_textos()
    assert app.header.btn_tema.cget("text") == texto_inicial_tema
    assert app.header.btn_grimorio.cget("text") == texto_inicial_grimorio


def test_remover_item_durante_execucao_nao_reativa_botao_iniciar_nem_duplica_processo(app_interface, mocker):
    """Regressão: remover item da fila com tradução em andamento não pode voltar o botão
    para 'INICIAR TRADUÇÃO' nem permitir que duas threads do Orquestrador rodem em paralelo."""
    import threading

    from tradutor.controlador import ControladorApp
    from tradutor.orquestrador import OrquestradorTraducoes

    app = app_interface
    I18n.definir_idioma("pt-br")
    orq = OrquestradorTraducoes()
    ctrl = ControladorApp(app, orq)
    mocker.patch.object(ctrl, "on_files_selected")

    app.files = ["video_sem_legenda.mkv", "video_com_legenda.mkv"]
    app._sincronizar_fila()

    # Simula início do processamento do primeiro vídeo (lote em andamento)
    evento_bloqueio = threading.Event()
    evento_concluido = threading.Event()
    contagem_execucoes = []

    def fake_process_files(files, *_args):
        contagem_execucoes.append(list(files))
        evento_bloqueio.wait(timeout=2.0)
        orq._is_running = False
        evento_concluido.set()

    mocker.patch.object(orq, "_process_files", side_effect=fake_process_files)

    try:
        ctrl.start_translation(app.files, "auto", "pt", False)
        assert bool(app.footer.btn_cancelar.winfo_manager()) is True
        assert bool(app.footer.btn_run.winfo_manager()) is False

        # Usuário tenta remover o segundo vídeo enquanto o primeiro ainda está processando
        app._remover_arquivo("video_com_legenda.mkv")

        # 1. O botão NÃO pode voltar para INICIAR TRADUÇÃO enquanto o lote estiver rodando
        assert bool(app.footer.btn_run.winfo_manager()) is False, (
            "O botão 'INICIAR TRADUÇÃO' reapareceu indevidamente durante a execução!"
        )
        assert bool(app.footer.btn_cancelar.winfo_manager()) is True

        # 2. Tentativa de chamar start() novamente enquanto já está rodando deve ser ignorada
        orq.start(app.files, "auto", "pt", False)
        evento_bloqueio.set()
        evento_concluido.wait(timeout=2.0)

        assert len(contagem_execucoes) == 1, "O Orquestrador permitiu duas execuções simultâneas em paralelo!"
    finally:
        evento_bloqueio.set()
        if getattr(orq, "_thread", None) and orq._thread.is_alive():
            orq._thread.join(timeout=2.0)
        app._em_execucao = False
        app.footer.configurar_modo_pronto(False)
        app.files = []
        app._sincronizar_fila()
        app.update_idletasks()


def test_locales_sobrios_sem_emojis_decorativos():
    """Garante que os arquivos de tradução não contêm emojis decorativos de dashboard."""
    import json

    emojis_proibidos = ("🎨", "⚙", "🗑", "🌐", "📖", "📁", "🔍", "🔄")
    pasta_locales = I18n._diretorio_locales
    for codigo in I18n.IDIOMAS_SUPORTADOS:
        caminho = os.path.join(pasta_locales, f"{codigo}.json")
        with open(caminho, encoding="utf-8") as f:
            dados = json.load(f)
        for chave, valor in dados.items():
            for emoji in emojis_proibidos:
                assert emoji not in valor, (
                    f"[{codigo}.json] Emoji '{emoji}' encontrado na chave '{chave}': {valor}"
                )


def test_verificacao_atualizacao_ao_iniciar_controlador(mocker):
    """Garante que o ControladorApp dispara checagem assíncrona ao iniciar conforme preferência."""
    from tradutor.atualizador import ResultadoAtualizacao, VerificadorAtualizacao
    from tradutor.config_usuario import PreferenciasUsuario
    from tradutor.controlador import ControladorApp

    mock_view = mocker.MagicMock()
    mock_model = mocker.MagicMock()

    # 1. Caso com preferência ATIVADA e nova versão disponível
    mocker.patch.object(PreferenciasUsuario, "obter", side_effect=lambda k, p=None: True if k == "verificar_atualizacoes_ao_iniciar" else p)
    res_nova = ResultadoAtualizacao(
        sucesso=True,
        atualizacao_disponivel=True,
        versao_atual="v2.9.0",
        versao_remota="v2.9.1",
        url_download="https://github.com/CaioRosa96/TradutorDeLegendas/releases/tag/v2.9.1",
    )
    mocker.patch.object(VerificadorAtualizacao, "verificar", return_value=res_nova)

    ControladorApp(mock_view, mock_model)
    # Aguarda a thread de fundo finalizar
    import time
    time.sleep(0.1)

    mock_view.perguntar_atualizacao.assert_called_once_with(
        "v2.9.1",
        "v2.9.0",
        "https://github.com/CaioRosa96/TradutorDeLegendas/releases/tag/v2.9.1",
    )

    # 2. Caso com preferência DESATIVADA
    mock_view.reset_mock()
    mocker.patch.object(VerificadorAtualizacao, "verificar")
    mocker.patch.object(PreferenciasUsuario, "obter", side_effect=lambda k, p=None: False if k == "verificar_atualizacoes_ao_iniciar" else p)

    ControladorApp(mock_view, mock_model)
    time.sleep(0.05)
    VerificadorAtualizacao.verificar.assert_not_called()
    mock_view.perguntar_atualizacao.assert_not_called()


def test_interface_perguntar_atualizacao_abre_navegador_se_confirmado(app_interface, mocker):
    """Garante que InterfaceGrafica.perguntar_atualizacao abre navegador apenas ao confirmar."""
    mock_askyesno = mocker.patch("tradutor.interface.messagebox.askyesno", return_value=True)
    mock_webbrowser = mocker.patch("webbrowser.open_new_tab")

    mocker.patch.object(app_interface, "after", side_effect=lambda ms, fn: fn())
    app_interface.perguntar_atualizacao("v2.9.1", "v2.9.0", "https://github.com/exemplo")

    mock_askyesno.assert_called_once()
    mock_webbrowser.assert_called_once_with("https://github.com/exemplo")

    # Caso recusado: não deve abrir navegador
    mock_webbrowser.reset_mock()
    mock_askyesno.return_value = False
    app_interface.perguntar_atualizacao("v2.9.1", "v2.9.0", "https://github.com/exemplo")
    mock_webbrowser.assert_not_called()


def test_modal_config_switch_atualizacoes(app_interface, mocker):
    """Garante que o switch de atualizações ao iniciar reflete e persiste as preferências."""
    from tradutor.config_usuario import PreferenciasUsuario
    from tradutor.ui.modal_config import ModalConfiguracoes

    PreferenciasUsuario.definir("verificar_atualizacoes_ao_iniciar", True)
    modal = ModalConfiguracoes(app_interface)
    try:
        assert hasattr(modal, "sw_atualizacoes")
        assert modal.sw_atualizacoes.get() == 1

        # Desativa o switch
        modal.sw_atualizacoes.deselect()
        modal._salvar_switches()
        assert PreferenciasUsuario.obter("verificar_atualizacoes_ao_iniciar") is False

        # Reativa o switch
        modal.sw_atualizacoes.select()
        modal._salvar_switches()
        assert PreferenciasUsuario.obter("verificar_atualizacoes_ao_iniciar") is True
    finally:
        modal.destroy()


def test_modal_config_abas_modulares_e_troca_idioma(app_interface):
    """Garante que ModalConfiguracoes compõe as 3 abas modulares e atualiza textos ao trocar idioma."""
    import customtkinter as ctk

    from tradutor.ui.config import AbaGeralConfig, AbaSistemaConfig, AbaSobreConfig
    from tradutor.ui.modal_config import ModalConfiguracoes

    I18n.definir_idioma("pt-br")
    modal = ModalConfiguracoes(app_interface)
    try:
        assert isinstance(modal._aba_geral, AbaGeralConfig)
        assert isinstance(modal._aba_geral.container, ctk.CTkScrollableFrame)
        assert isinstance(modal._aba_sistema, AbaSistemaConfig)
        assert isinstance(modal._aba_sobre, AbaSobreConfig)
        assert modal._nome_aba_geral == I18n.t("aba_geral")
        assert modal._nome_aba_sistema == I18n.t("aba_sistema")
        assert modal._nome_aba_sobre == I18n.t("aba_sobre")

        nome_geral_pt = modal._nome_aba_geral
        modal._ao_selecionar_idioma(I18n.IDIOMAS_SUPORTADOS["en"])
        assert I18n.obter_idioma() == "en"
        assert modal._nome_aba_geral == I18n.t("aba_geral")
        assert modal._nome_aba_geral != nome_geral_pt
        assert modal._nome_aba_sistema == I18n.t("aba_sistema")
        assert modal._nome_aba_sobre == I18n.t("aba_sobre")
        assert modal.lbl_cache_info.cget("text")
        assert "Version" in modal.lbl_sobre_versao.cget("text")

        modal._ao_selecionar_idioma(I18n.IDIOMAS_SUPORTADOS["pt-br"])
        assert I18n.obter_idioma() == "pt-br"
        assert modal._nome_aba_geral == nome_geral_pt
        assert "Versão" in modal.lbl_sobre_versao.cget("text")
    finally:
        I18n.definir_idioma("pt-br")
        modal.destroy()


def test_inicializacao_interface_classica(tmp_path):
    """Garante que a interface clássica pode ser instanciada e configurada com o Controller."""
    raiz_projeto = os.path.abspath(os.path.join(os.path.dirname(__file__), "../../"))
    prefs_temp = str(tmp_path / "preferencias_classica.json")
    script = (
        "import tradutor.interface_classica as mod_classica\n"
        "from tradutor.config_usuario import PreferenciasUsuario\n"
        "from tradutor.controlador import ControladorApp\n"
        "from tradutor.interface_classica import InterfaceGrafica as InterfaceClassica\n"
        "from tradutor.orquestrador import OrquestradorTraducoes\n"
        f"PreferenciasUsuario.ARQUIVO_PREFERENCIAS = {prefs_temp!r}\n"
        "PreferenciasUsuario._dados = None\n"
        "mod_classica.HAS_DND = False\n"
        "app = InterfaceClassica()\n"
        "try:\n"
        "    model = OrquestradorTraducoes()\n"
        "    controller = ControladorApp(app, model)\n"
        "    assert app._controller is controller\n"
        "    assert 'Tradutor' in app.title()\n"
        "finally:\n"
        "    app.update_idletasks()\n"
        "    app.destroy()\n"
    )
    env = os.environ.copy()
    env.setdefault("TRADUTOR_LOG_DIR", str(tmp_path / "logs_classica"))
    proc = subprocess.run(
        [sys.executable, "-c", script],
        cwd=raiz_projeto,
        env=env,
        capture_output=True,
        text=True,
        timeout=30,
        check=False,
    )
    assert proc.returncode == 0, f"Falha na interface clássica:\nSTDOUT:\n{proc.stdout}\nSTDERR:\n{proc.stderr}"


