"""Aba de configurações gerais (idioma, preferências e IA Whisper local)."""

import customtkinter as ctk

from ...config_usuario import PreferenciasUsuario
from ...i18n import I18n
from ..modal_whisper import PainelSeletorWhisper
from ..tema import CORES
from .componentes import FabricaComponentesConfig


class AbaGeralConfig:
    """Gerencia os controles da aba Geral no modal de configurações."""

    def __init__(
        self,
        aba: ctk.CTkBaseClass,
        fabrica: FabricaComponentesConfig,
        ao_selecionar_idioma_cb,
    ):
        self._fabrica = fabrica
        self._ao_selecionar_idioma_cb = ao_selecionar_idioma_cb
        self._construir(aba)

    def _construir(self, aba: ctk.CTkBaseClass):
        self.lbl_sec_pref = self._fabrica.criar_label_secao(aba, "sec_preferencias", pady=(8, 4))

        frame_idioma = self._fabrica.criar_frame_card(aba)
        self.lbl_idioma_tit = ctk.CTkLabel(
            frame_idioma,
            text=I18n.t("lbl_idioma_app"),
            font=(self._fabrica.fonte_ui, 11),
            text_color=CORES["texto_principal"],
        )
        self.lbl_idioma_tit.pack(side="left", padx=12, pady=8)

        idioma_atual = I18n.IDIOMAS_SUPORTADOS.get(I18n.obter_idioma(), "Português (Brasil)")
        self.cmb_idioma = self._fabrica.criar_dropdown(
            frame_idioma,
            list(I18n.IDIOMAS_SUPORTADOS.values()),
            self._ao_selecionar_idioma_cb,
            idioma_atual,
        )
        self.cmb_idioma.pack(side="right", padx=12, pady=8)

        self.sw_som = self._fabrica.criar_switch(aba, "sw_som_notif", "tocar_som", True, self.salvar_switches)
        self.sw_pasta = self._fabrica.criar_switch(aba, "sw_abrir_pasta", "abrir_pasta_ao_concluir", False, self.salvar_switches)
        self.sw_anilist = self._fabrica.criar_switch(aba, "sw_auto_anilist", "auto_alimentar_anilist", True, self.salvar_switches)
        self.sw_atualizacoes = self._fabrica.criar_switch(
            aba, "sw_verificar_atualizacoes", "verificar_atualizacoes_ao_iniciar", True, self.salvar_switches
        )

        self.lbl_sec_ia = self._fabrica.criar_label_secao(aba, "sec_ia_whisper")
        self.painel_whisper = PainelSeletorWhisper(aba)
        self.painel_whisper.pack(fill="x", padx=14, pady=4)
        self.sw_forcar_whisper = self._fabrica.criar_switch(
            aba, "sw_forcar_transcricao", "forcar_transcricao", False, self.salvar_switches
        )

    def salvar_switches(self):
        """Persiste o estado das opções booleanas no arquivo de preferências."""
        PreferenciasUsuario.definir("tocar_som", bool(self.sw_som.get()))
        PreferenciasUsuario.definir("abrir_pasta_ao_concluir", bool(self.sw_pasta.get()))
        PreferenciasUsuario.definir("auto_alimentar_anilist", bool(self.sw_anilist.get()))
        PreferenciasUsuario.definir("forcar_transcricao", bool(self.sw_forcar_whisper.get()))
        PreferenciasUsuario.definir("verificar_atualizacoes_ao_iniciar", bool(self.sw_atualizacoes.get()))

    def redefinir_textos(self):
        """Atualiza dinamicamente os rótulos da aba após mudança de idioma."""
        self.lbl_sec_pref.configure(text=I18n.t("sec_preferencias"))
        self.lbl_idioma_tit.configure(text=I18n.t("lbl_idioma_app"))
        self.sw_som.configure(text=I18n.t("sw_som_notif"))
        self.sw_pasta.configure(text=I18n.t("sw_abrir_pasta"))
        self.sw_anilist.configure(text=I18n.t("sw_auto_anilist"))
        self.sw_atualizacoes.configure(text=I18n.t("sw_verificar_atualizacoes"))
        self.lbl_sec_ia.configure(text=I18n.t("sec_ia_whisper"))
        self.painel_whisper.lbl_titulo.configure(text=I18n.t("lbl_modelo_whisper"))
        self.painel_whisper.atualizar_opcoes()
        self.sw_forcar_whisper.configure(text=I18n.t("sw_forcar_transcricao"))
