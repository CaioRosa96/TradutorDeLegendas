"""Janela modal de Configurações Gerais, IA Local, Armazenamento e Informações do Sistema."""

import customtkinter as ctk

from ..cache import CacheTraducoes
from ..i18n import I18n
from .config import (
    AbaGeralConfig,
    AbaSistemaConfig,
    AbaSobreConfig,
    FabricaComponentesConfig,
)
from .tema import CORES


class ModalConfiguracoes(ctk.CTkToplevel):
    """Modal em abas para configurações de idioma, IA local Whisper, sistema, cache e sobre o projeto."""

    def __init__(self, master, ao_alterar_idioma_cb=None):
        super().__init__(master)
        self.title(I18n.t("modal_config_titulo"))
        self.geometry("650x630")
        self.minsize(590, 560)
        self.configure(fg_color=CORES["bg_janela"])
        self.transient(master)
        self.after(50, self.focus)

        self._ao_alterar_idioma_cb = ao_alterar_idioma_cb
        self._cache = CacheTraducoes()

        self._fabrica = FabricaComponentesConfig(
            fonte_ui=CORES.get("fonte_ui", "Segoe UI"),
            largura_borda=CORES.get("borda_largura", 1),
            raio_card=CORES.get("raio_card", 2),
        )

        self._nome_aba_geral = I18n.t("aba_geral")
        self._nome_aba_sistema = I18n.t("aba_sistema")
        self._nome_aba_sobre = I18n.t("aba_sobre")

        self._construir_interface()

    def _construir_interface(self):
        """Monta o container tabview e compõe as 3 abas especializadas."""
        self.tabview = ctk.CTkTabview(
            self,
            fg_color=CORES["bg_sidebar"],
            border_color=CORES["borda_card"],
            border_width=self._fabrica.largura_borda,
            corner_radius=self._fabrica.raio_card,
            segmented_button_fg_color=CORES["bg_card"],
            segmented_button_selected_color=CORES["destaque_azul"],
            segmented_button_selected_hover_color=CORES["destaque_azul_hover"],
            segmented_button_unselected_color=CORES["bg_card"],
            segmented_button_unselected_hover_color=CORES["bg_card_hover"],
            text_color=CORES.get("btn_destaque_txt", "#ffffff"),
        )
        self.tabview.pack(fill="both", expand=True, padx=14, pady=12)

        aba_geral_tab = self.tabview.add(self._nome_aba_geral)
        aba_sistema_tab = self.tabview.add(self._nome_aba_sistema)
        aba_sobre_tab = self.tabview.add(self._nome_aba_sobre)

        self._aba_geral = AbaGeralConfig(aba_geral_tab, self._fabrica, self._ao_selecionar_idioma)
        self._aba_sistema = AbaSistemaConfig(aba_sistema_tab, self, self._fabrica, self._cache)
        self._aba_sobre = AbaSobreConfig(aba_sobre_tab, self, self._fabrica)

    @property
    def sw_som(self):
        return self._aba_geral.sw_som

    @property
    def sw_pasta(self):
        return self._aba_geral.sw_pasta

    @property
    def sw_anilist(self):
        return self._aba_geral.sw_anilist

    @property
    def sw_atualizacoes(self):
        return self._aba_geral.sw_atualizacoes

    @property
    def sw_forcar_whisper(self):
        return self._aba_geral.sw_forcar_whisper

    @property
    def painel_whisper(self):
        return self._aba_geral.painel_whisper

    @property
    def cmb_idioma(self):
        return self._aba_geral.cmb_idioma

    @property
    def cmb_provedor(self):
        return self._aba_geral.cmb_provedor

    @property
    def lbl_status_provedor(self):
        return self._aba_geral.lbl_status_provedor

    @property
    def cmb_politica(self):
        return self._aba_sistema.cmb_politica

    @property
    def cmb_formato_saida(self):
        return self._aba_sistema.cmb_formato_saida

    @property
    def lbl_mkv_status(self):
        return self._aba_sistema.lbl_mkv_status

    @property
    def lbl_cache_info(self):
        return self._aba_sistema.lbl_cache_info

    @property
    def lbl_sobre_versao(self):
        return self._aba_sobre.lbl_sobre_versao

    def _salvar_switches(self):
        """Persiste o estado das opções booleanas no arquivo de preferências."""
        self._aba_geral.salvar_switches()

    def _ao_selecionar_idioma(self, valor_visivel: str):
        codigo = next((k for k, v in I18n.IDIOMAS_SUPORTADOS.items() if v == valor_visivel), "pt-br")
        I18n.definir_idioma(codigo)
        self._redefinir_textos()
        if self._ao_alterar_idioma_cb:
            self._ao_alterar_idioma_cb(codigo)

    def _redefinir_textos(self):
        """Atualiza dinamicamente todos os textos da janela após mudança de idioma."""
        self.title(I18n.t("modal_config_titulo"))
        self._aba_geral.redefinir_textos()
        self._aba_sistema.redefinir_textos()
        self._aba_sobre.redefinir_textos()

        novo_geral = I18n.t("aba_geral")
        novo_sistema = I18n.t("aba_sistema")
        novo_sobre = I18n.t("aba_sobre")
        if self._nome_aba_geral != novo_geral:
            self.tabview.rename(self._nome_aba_geral, novo_geral)
            self._nome_aba_geral = novo_geral
        if self._nome_aba_sistema != novo_sistema:
            self.tabview.rename(self._nome_aba_sistema, novo_sistema)
            self._nome_aba_sistema = novo_sistema
        if self._nome_aba_sobre != novo_sobre:
            self.tabview.rename(self._nome_aba_sobre, novo_sobre)
            self._nome_aba_sobre = novo_sobre
