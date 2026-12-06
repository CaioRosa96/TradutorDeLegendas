"""Aba de configurações gerais (idioma, preferências, motor de tradução e Whisper local)."""

import os

import customtkinter as ctk

from ...config import GerenciadorConfig
from ...config_usuario import PreferenciasUsuario
from ...i18n import I18n
from ...tradutores.env_config import status_credenciais_provedor
from ..modal_whisper import PainelSeletorWhisper
from ..tema import CORES
from .componentes import FabricaComponentesConfig


class AbaGeralConfig:
    """Gerencia os controles da aba Geral no modal de configurações."""

    PROVEDORES_MAP = {
        "google": "opt_provedor_google",
        "deepl": "opt_provedor_deepl",
        "gemini": "opt_provedor_gemini",
        "openai_compat": "opt_provedor_openai_compat",
    }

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
        self.container = ctk.CTkScrollableFrame(aba, fg_color="transparent", corner_radius=0)
        self.container.pack(fill="both", expand=True)

        self.lbl_sec_pref = self._fabrica.criar_label_secao(self.container, "sec_preferencias", pady=(8, 4))

        frame_idioma = self._fabrica.criar_frame_card(self.container)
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

        self._construir_seletor_provedor(self.container)

        self.sw_som = self._fabrica.criar_switch(self.container, "sw_som_notif", "tocar_som", True, self.salvar_switches)
        self.sw_pasta = self._fabrica.criar_switch(self.container, "sw_abrir_pasta", "abrir_pasta_ao_concluir", False, self.salvar_switches)
        self.sw_anilist = self._fabrica.criar_switch(self.container, "sw_auto_anilist", "auto_alimentar_anilist", True, self.salvar_switches)
        self.sw_atualizacoes = self._fabrica.criar_switch(
            self.container, "sw_verificar_atualizacoes", "verificar_atualizacoes_ao_iniciar", True, self.salvar_switches
        )

        self.lbl_sec_ia = self._fabrica.criar_label_secao(self.container, "sec_ia_whisper")
        self.painel_whisper = PainelSeletorWhisper(self.container)
        self.painel_whisper.pack(fill="x", padx=14, pady=4)
        self.sw_forcar_whisper = self._fabrica.criar_switch(
            self.container, "sw_forcar_transcricao", "forcar_transcricao", False, self.salvar_switches
        )
        self.sw_forcar_whisper.pack_configure(pady=(4, 10))

    def _construir_seletor_provedor(self, aba: ctk.CTkBaseClass):
        frame_prov = self._fabrica.criar_frame_card(aba)
        linha_topo = ctk.CTkFrame(frame_prov, fg_color="transparent")
        linha_topo.pack(fill="x", padx=12, pady=(8, 4))

        self.lbl_provedor_tit = ctk.CTkLabel(
            linha_topo,
            text=I18n.t("lbl_provedor_traducao"),
            font=(self._fabrica.fonte_ui, 11),
            text_color=CORES["texto_principal"],
        )
        self.lbl_provedor_tit.pack(side="left")

        chave_prov = PreferenciasUsuario.obter("provedor_traducao", "google")
        self.cmb_provedor = self._fabrica.criar_dropdown(
            linha_topo,
            [I18n.t(v) for v in self.PROVEDORES_MAP.values()],
            self._ao_alterar_provedor,
            I18n.t(self.PROVEDORES_MAP.get(chave_prov, "opt_provedor_google")),
        )
        self.cmb_provedor.pack(side="right")

        linha_status = ctk.CTkFrame(frame_prov, fg_color="transparent")
        linha_status.pack(fill="x", padx=12, pady=(0, 8))

        self.lbl_status_provedor = ctk.CTkLabel(
            linha_status,
            text="",
            font=(self._fabrica.fonte_ui, 10),
            justify="left",
        )
        self.lbl_status_provedor.pack(side="left")

        self.btn_abrir_env = self._fabrica.criar_botao(
            linha_status,
            "btn_abrir_pasta_env",
            self._abrir_pasta_env,
            estilo="secundario",
            width=120,
        )
        self.btn_abrir_env.pack(side="right")
        self.atualizar_status_provedor(chave_prov)

    def _ao_alterar_provedor(self, valor_visivel: str):
        chave = next((k for k, v in self.PROVEDORES_MAP.items() if I18n.t(v) == valor_visivel), "google")
        PreferenciasUsuario.definir("provedor_traducao", chave)
        self.atualizar_status_provedor(chave)

    def atualizar_status_provedor(self, provedor: str | None = None):
        """Atualiza o indicador somente-leitura de disponibilidade de credenciais no ambiente."""
        prov = provedor or PreferenciasUsuario.obter("provedor_traducao", "google")
        ok, detalhe = status_credenciais_provedor(prov)
        if prov == "google":
            texto = I18n.t("lbl_provedor_status_gratuito")
            cor = CORES["destaque_verde"]
        elif ok:
            texto = I18n.t("lbl_provedor_status_ok").format(detalhe)
            cor = CORES["destaque_verde"]
        else:
            texto = I18n.t("lbl_provedor_status_ausente").format(detalhe)
            cor = CORES["destaque_vermelho"]
        self.lbl_status_provedor.configure(text=texto, text_color=cor)

    @staticmethod
    def _abrir_pasta_env():
        """Abre no Explorer a pasta de execução onde reside o arquivo .env local."""
        pasta = GerenciadorConfig.DIRETORIO_EXECUCAO
        if os.name == "nt" and os.path.isdir(pasta) and hasattr(os, "startfile"):
            os.startfile(pasta)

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
        self.lbl_provedor_tit.configure(text=I18n.t("lbl_provedor_traducao"))
        self.cmb_provedor.configure(values=[I18n.t(v) for v in self.PROVEDORES_MAP.values()])
        chave_prov = PreferenciasUsuario.obter("provedor_traducao", "google")
        self.cmb_provedor.set(I18n.t(self.PROVEDORES_MAP.get(chave_prov, "opt_provedor_google")))
        self.btn_abrir_env.configure(text=I18n.t("btn_abrir_pasta_env"))
        self.atualizar_status_provedor(chave_prov)

        self.sw_som.configure(text=I18n.t("sw_som_notif"))
        self.sw_pasta.configure(text=I18n.t("sw_abrir_pasta"))
        self.sw_anilist.configure(text=I18n.t("sw_auto_anilist"))
        self.sw_atualizacoes.configure(text=I18n.t("sw_verificar_atualizacoes"))
        self.lbl_sec_ia.configure(text=I18n.t("sec_ia_whisper"))
        self.painel_whisper.redefinir_textos()
        self.sw_forcar_whisper.configure(text=I18n.t("sw_forcar_transcricao"))
