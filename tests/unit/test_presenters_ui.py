"""Testes offline dos presenters Zero-GUI de dependencias, temas e Grimorio."""
from __future__ import annotations

from pathlib import Path

import pytest

from tradutor.ui.dependencias_presenter import DependenciasPresenter, EstadoUiDependencias
from tradutor.ui.grimorio_presenter import GrimorioPresenter
from tradutor.ui.tema_presenter import ItemTemaUi, TemaPresenter


class TestDependenciasPresenter:
    def test_calcular_progresso_limites_e_total_zero(self) -> None:
        assert DependenciasPresenter.calcular_progresso(0, 0) == (0.0, 0, 0.0, 0.0)
        fracao, pct, mb_b, mb_t = DependenciasPresenter.calcular_progresso(3 * 1024 * 1024, 2 * 1024 * 1024)
        assert fracao == 1.0 and pct == 100
        assert mb_b == pytest.approx(3.0) and mb_t == pytest.approx(2.0)
        assert DependenciasPresenter.calcular_progresso(-5, 10)[0] == 0.0

    def test_fluxo_download_sucesso(self) -> None:
        p = DependenciasPresenter()
        inicial = p.iniciar_download()
        assert isinstance(inicial, EstadoUiDependencias)
        assert inicial.chave_status == "lbl_dep_instalando_winget"
        assert inicial.progresso_indeterminado and not inicial.botoes_habilitados
        assert p.baixando and not p.cancelado
        assert p.iniciar_download() is None

        prog = p.progresso(512 * 1024, 1024 * 1024)
        assert prog.chave_status == "lbl_dep_baixando"
        assert prog.args_status[0] == 50
        assert prog.fracao_progresso == pytest.approx(0.5)
        assert not prog.progresso_indeterminado

        fim = p.concluir_download(True, "C:/mkv")
        assert fim.chave_status == "lbl_dep_sucesso" and fim.args_status == ("C:/mkv",)
        assert fim.token_cor == "destaque_verde" and not p.baixando

    def test_fluxo_download_erro_reabilita_botoes(self) -> None:
        p = DependenciasPresenter()
        p.iniciar_download()
        erro = p.concluir_download(False, "")
        assert erro.chave_status == "lbl_dep_erro_download"
        assert erro.botoes_habilitados and erro.token_cor == "destaque_vermelho"
        assert p.iniciar_download() is not None

    def test_selecionar_pasta_valida_invalida_e_ignorada(self) -> None:
        p = DependenciasPresenter()
        assert p.selecionar_pasta("", lambda _: (True, "x")) is None

        invalida = p.selecionar_pasta("C:/nada", lambda _: (False, ""))
        assert invalida is not None and invalida.chave_status == "lbl_dep_pasta_invalida"

        valida = p.selecionar_pasta("C:/mkv", lambda pasta: (True, pasta + "/ok"))
        assert valida is not None and valida.args_status == ("C:/mkv/ok",)

        p.iniciar_download()
        assert p.selecionar_pasta("C:/mkv", lambda _: (True, "x")) is None

    def test_cancelar_e_finalizar_idempotente(self) -> None:
        p = DependenciasPresenter()
        p.cancelar()
        assert p.cancelado
        assert p.finalizar() is True
        assert p.decidido
        assert p.finalizar() is False
        assert p.iniciar_download() is None
        assert p.selecionar_pasta("C:/mkv", lambda _: (True, "x")) is None


class TestTemaPresenter:
    def test_listar_ordem_canonica_extras_e_ativo(self) -> None:
        itens = TemaPresenter.listar("claro", ["ms_dos", "zeta", "claro", "escuro", "alto_contraste", "claro"])
        assert [i.chave for i in itens] == ["escuro", "claro", "alto_contraste", "ms_dos", "zeta"]
        ativos = [i for i in itens if i.ativo]
        assert len(ativos) == 1 and ativos[0].chave == "claro"

    def test_item_ativo_e_inativo_tokens_e_rotulo(self) -> None:
        ativo, inativo = TemaPresenter.listar("escuro", ["escuro", "claro"])
        assert isinstance(ativo, ItemTemaUi)
        assert ativo.chave_nome_i18n == "tema_escuro_nome"
        assert ativo.chave_desc_i18n == "tema_escuro_desc"
        assert ativo.chave_botao_i18n == "tema_btn_ativo"
        assert (ativo.token_fundo, ativo.token_borda, ativo.token_botao) == (
            "bg_card_hover",
            "destaque_azul",
            "destaque_verde",
        )
        assert ativo.token_botao_hover == "destaque_verde_hover" and ativo.peso_fonte == "bold"
        assert ativo.formatar_rotulo("Escuro") == "* Escuro"
        assert inativo.chave_botao_i18n == "tema_btn_aplicar"
        assert inativo.token_botao_hover == "destaque_azul_hover" and inativo.peso_fonte == "normal"
        assert inativo.formatar_rotulo("Claro") == "  Claro"

    def test_validar_chave_e_resolver_modo(self) -> None:
        temas = {"escuro": {"ctk_mode": "Dark"}, "claro": {"ctk_mode": "Light"}, "bug": {"ctk_mode": "Neon"}}
        assert TemaPresenter.validar_chave("claro", temas)
        assert not TemaPresenter.validar_chave("", temas)
        assert not TemaPresenter.validar_chave("inexistente", temas)
        assert TemaPresenter.resolver_modo_ctk("claro", temas) == "Light"
        assert TemaPresenter.resolver_modo_ctk("bug", temas) == "Dark"
        assert TemaPresenter.resolver_modo_ctk("inexistente", temas) == "Dark"

    def test_temas_reais_estao_cobertos_pela_ordem(self) -> None:
        from tradutor.ui.tema import TEMAS

        assert set(TemaPresenter.ORDEM_EXIBICAO) == set(TEMAS)


class TestGrimorioPresenter:
    def _montar(self, tmp_path: Path) -> tuple[str, str]:
        global_txt = tmp_path / "glossario.txt"
        global_txt.write_text("# comentario\nGoku\n\nVegeta\n", encoding="utf-8")
        pasta = tmp_path / "glossarios"
        pasta.mkdir()
        (pasta / "Bleach.txt").write_text("Ichigo\nRukia\n", encoding="utf-8")
        (pasta / "LEIA_ME.txt").write_text("instrucoes\n", encoding="utf-8")
        (pasta / "notas.md").write_text("x\n", encoding="utf-8")
        (pasta / "pasta.txt").mkdir()
        (pasta / "Corrompido.txt").write_bytes(b"\xff\xfe\xfa")
        return str(global_txt), str(pasta)

    def test_carregar_indexa_global_primeiro_e_ignora_invalidos(self, tmp_path: Path) -> None:
        arq_global, pasta = self._montar(tmp_path)
        glossarios = GrimorioPresenter.carregar(arq_global, pasta, "Global")
        assert list(glossarios) == ["Global", "Bleach", "Corrompido"]
        assert glossarios["Global"]["termos"] == ["Goku", "Vegeta"]
        assert glossarios["Global"]["tipo"] == "global"
        assert glossarios["Bleach"]["tipo"] == "anime"
        assert glossarios["Corrompido"]["termos"] == []
        assert GrimorioPresenter.primeiro(glossarios) == "Global"

    def test_carregar_sem_arquivos(self, tmp_path: Path) -> None:
        assert GrimorioPresenter.carregar("", "", "Global") == {}
        assert GrimorioPresenter.carregar(str(tmp_path / "x.txt"), str(tmp_path / "nada"), "G") == {}
        assert GrimorioPresenter.primeiro({}) is None
        assert GrimorioPresenter.ler_termos(str(tmp_path / "inexistente.txt")) == []

    def test_filtrar_rotulo_termos_e_texto(self) -> None:
        glossarios = {"Bleach": {"termos": ["Ichigo", "Rukia"]}, "One Piece": {"termos": []}}
        assert GrimorioPresenter.filtrar(glossarios, "  PIECE ") == ["One Piece"]
        assert GrimorioPresenter.filtrar(glossarios, "") == ["Bleach", "One Piece"]
        assert GrimorioPresenter.rotulo_botao("Bleach", glossarios["Bleach"]) == "Bleach [2]"
        assert GrimorioPresenter.rotulo_botao("Vazio", {}) == "Vazio [0]"
        assert GrimorioPresenter.termos_de(glossarios, "Bleach") == ["Ichigo", "Rukia"]
        assert GrimorioPresenter.termos_de(glossarios, "Naruto") == []
        assert GrimorioPresenter.texto_termos(["A", "B"]) == "A\nB"
