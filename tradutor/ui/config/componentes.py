"""Fábrica DRY de componentes estilizados para as abas do modal de configurações."""

import customtkinter as ctk

from ...config_usuario import PreferenciasUsuario
from ...i18n import I18n
from ..tema import CORES


class FabricaComponentesConfig:
    """Centraliza a criação de widgets padronizados conforme o tema utilitário ativo."""

    def __init__(self, fonte_ui: str, largura_borda: int, raio_card: int):
        self.fonte_ui = fonte_ui
        self.largura_borda = largura_borda
        self.raio_card = raio_card

    def criar_frame_card(self, master: ctk.CTkBaseClass) -> ctk.CTkFrame:
        """Cria container padronizado para agrupamento visual de controles."""
        frame = ctk.CTkFrame(
            master,
            fg_color=CORES["bg_card"],
            border_color=CORES["borda_card"],
            border_width=self.largura_borda,
            corner_radius=self.raio_card,
        )
        frame.pack(fill="x", padx=14, pady=6)
        return frame

    def criar_dropdown(
        self,
        master: ctk.CTkBaseClass,
        opcoes: list[str],
        comando,
        valor_inicial: str,
    ) -> ctk.CTkOptionMenu:
        """Cria menu suspenso com estilização padronizada do tema utilitário."""
        cmb = ctk.CTkOptionMenu(
            master,
            values=opcoes,
            command=comando,
            fg_color=CORES["combo_bg"],
            button_color=CORES["combo_btn"],
            button_hover_color=CORES["bg_card_hover"],
            dropdown_fg_color=CORES["combo_bg"],
            dropdown_text_color=CORES["texto_principal"],
            dropdown_hover_color=CORES["bg_card_hover"],
            text_color=CORES["texto_principal"],
            font=(self.fonte_ui, 11),
            dropdown_font=(self.fonte_ui, 11),
            corner_radius=self.raio_card,
            height=28,
        )
        cmb.set(valor_inicial)
        return cmb

    def criar_botao(
        self,
        master: ctk.CTkBaseClass,
        texto_i18n: str,
        comando,
        estilo: str = "primario",
        width: int | None = None,
    ) -> ctk.CTkButton:
        """Cria botão tipado segundo semântica utilitária."""
        configs = {
            "font": (self.fonte_ui, 10, "bold"),
            "corner_radius": self.raio_card,
            "height": 28,
            "command": comando,
        }
        if width:
            configs["width"] = width

        if estilo == "primario":
            configs.update({
                "fg_color": CORES["destaque_azul"],
                "hover_color": CORES["destaque_azul_hover"],
                "text_color": CORES.get("btn_destaque_txt", "#ffffff"),
            })
        elif estilo == "secundario":
            configs.update({
                "fg_color": CORES["bg_sidebar"],
                "hover_color": CORES["bg_card_hover"],
                "border_color": CORES["borda_card"],
                "border_width": self.largura_borda,
                "text_color": CORES["texto_principal"],
            })
        elif estilo == "perigo":
            configs.update({
                "fg_color": CORES["destaque_vermelho"],
                "hover_color": CORES["destaque_vermelho_hover"],
                "text_color": "white",
                "font": (self.fonte_ui, 11, "bold"),
            })

        return ctk.CTkButton(master, text=I18n.t(texto_i18n), **configs)

    def criar_label_secao(
        self,
        master: ctk.CTkBaseClass,
        chave_i18n: str,
        pady: tuple[int, int] = (12, 4),
    ) -> ctk.CTkLabel:
        """Cria rótulo de cabeçalho de seção padronizado."""
        lbl = ctk.CTkLabel(
            master,
            text=I18n.t(chave_i18n),
            font=(self.fonte_ui, 12, "bold"),
            text_color=CORES["texto_secundario"],
        )
        lbl.pack(anchor="w", padx=16, pady=pady)
        return lbl

    def criar_switch(
        self,
        master: ctk.CTkBaseClass,
        chave_i18n: str,
        chave_pref: str,
        padrao: bool,
        comando,
    ) -> ctk.CTkSwitch:
        """Cria switch estilizado integrado ao dicionário de preferências."""
        sw = ctk.CTkSwitch(
            master,
            text=I18n.t(chave_i18n),
            font=(self.fonte_ui, 11),
            text_color=CORES["texto_principal"],
            progress_color=CORES["destaque_verde"],
            fg_color=CORES.get("progressbar_bg", CORES["bg_card"]),
            button_color=CORES["texto_principal"],
            button_hover_color=CORES["destaque_azul"],
            command=comando,
        )
        if PreferenciasUsuario.obter(chave_pref, padrao):
            sw.select()
        sw.pack(anchor="w", padx=16, pady=4)
        return sw
