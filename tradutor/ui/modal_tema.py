"""Dialogo de selecao e troca rapida de temas visuais (Visualizar)."""

import customtkinter as ctk

from ..i18n import I18n
from .tema import CORES, TEMAS, definir_tema, obter_tema_ativo
from .tema_presenter import TemaPresenter


class ModalTemas(ctk.CTkToplevel):
    """Janela compacta de escolha e alternancia dinamica de temas visuais."""

    def __init__(self, master, ao_trocar_tema_cb=None):
        super().__init__(master)
        self.title(I18n.t("modal_tema_titulo"))
        self.geometry("420x320")
        self.minsize(380, 290)
        self.resizable(False, False)
        self.configure(fg_color=CORES["bg_janela"])
        self.transient(master)
        self.after(50, self.focus)

        self._ao_trocar_tema_cb = ao_trocar_tema_cb
        self._construir_interface()

    def _construir_interface(self):
        largura_borda = CORES.get("borda_largura", 1)
        raio_card = CORES.get("raio_card", 2)
        fonte_ui = CORES.get("fonte_ui", "Segoe UI")

        lbl_tit = ctk.CTkLabel(
            self,
            text=I18n.t("tema_titulo_topo"),
            font=(fonte_ui, 12, "bold"),
            text_color=CORES["texto_principal"],
        )
        lbl_tit.pack(pady=(12, 2))

        lbl_desc = ctk.CTkLabel(
            self,
            text=I18n.t("tema_subtitulo"),
            font=(fonte_ui, 11),
            text_color=CORES["texto_secundario"],
        )
        lbl_desc.pack(pady=(0, 10))

        container = ctk.CTkFrame(
            self,
            fg_color=CORES["bg_sidebar"],
            border_color=CORES["borda_card"],
            border_width=largura_borda,
            corner_radius=raio_card,
        )
        container.pack(fill="both", expand=True, padx=12, pady=(0, 12))

        for item in TemaPresenter.listar(obter_tema_ativo(), TEMAS.keys()):
            card = ctk.CTkFrame(
                container,
                fg_color=CORES[item.token_fundo],
                corner_radius=raio_card,
                border_width=largura_borda,
                border_color=CORES[item.token_borda],
                height=38,
            )
            card.pack(fill="x", padx=8, pady=4)
            card.pack_propagate(False)

            lbl_nome = ctk.CTkLabel(
                card,
                text=item.formatar_rotulo(I18n.t(item.chave_nome_i18n)),
                font=(fonte_ui, 11, item.peso_fonte),
                text_color=CORES["texto_principal"],
            )
            lbl_nome.pack(side="left", padx=10, pady=6)

            btn_aplicar = ctk.CTkButton(
                card,
                text=I18n.t(item.chave_botao_i18n),
                font=(fonte_ui, 10, "bold"),
                fg_color=CORES[item.token_botao],
                hover_color=CORES[item.token_botao_hover],
                text_color=CORES.get("btn_destaque_txt", "#ffffff"),
                corner_radius=raio_card,
                width=72,
                height=24,
                command=lambda k=item.chave: self._aplicar_tema(k),
            )
            btn_aplicar.pack(side="right", padx=8, pady=6)

    def _aplicar_tema(self, chave: str):
        if not TemaPresenter.validar_chave(chave, TEMAS):
            return
        definir_tema(chave)
        ctk.set_appearance_mode(TemaPresenter.resolver_modo_ctk(chave, TEMAS))

        if self._ao_trocar_tema_cb:
            self._ao_trocar_tema_cb(chave)

        self.destroy()
