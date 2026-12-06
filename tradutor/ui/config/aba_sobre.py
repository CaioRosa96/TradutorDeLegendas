"""Aba Sobre do modal de configurações (versão, links e verificador de atualização)."""

import threading
import webbrowser

import customtkinter as ctk

from ...atualizador import VerificadorAtualizacao
from ...i18n import I18n
from ...versao import InfoVersao
from ..tema import CORES
from .componentes import FabricaComponentesConfig


class AbaSobreConfig:
    """Gerencia a aba Sobre e a verificação assíncrona de novas versões."""

    def __init__(
        self,
        aba: ctk.CTkBaseClass,
        modal_pai: ctk.CTkToplevel,
        fabrica: FabricaComponentesConfig,
    ):
        self._modal_pai = modal_pai
        self._fabrica = fabrica
        self._construir(aba)

    def _construir(self, aba: ctk.CTkBaseClass):
        ctk.CTkLabel(
            aba,
            text="TRADUTOR DE LEGENDAS",
            font=(self._fabrica.fonte_ui, 16, "bold"),
            text_color=CORES["texto_principal"],
        ).pack(pady=(20, 2))

        texto_versao = InfoVersao.formatar_rotulo_sobre(I18n.t("lbl_versao"))
        self.lbl_sobre_versao = ctk.CTkLabel(
            aba,
            text=texto_versao,
            font=(self._fabrica.fonte_ui, 12),
            text_color=CORES["destaque_azul"],
        )
        self.lbl_sobre_versao.pack(pady=(0, 10))

        self.lbl_sobre_desc = ctk.CTkLabel(
            aba,
            text=I18n.t("desc_sobre"),
            font=(self._fabrica.fonte_ui, 11),
            text_color=CORES["texto_secundario"],
            justify="center",
        )
        self.lbl_sobre_desc.pack(pady=8)

        frame_acoes = ctk.CTkFrame(aba, fg_color="transparent")
        frame_acoes.pack(pady=10)

        self.btn_github = self._fabrica.criar_botao(
            frame_acoes,
            "btn_github",
            lambda: webbrowser.open_new_tab(VerificadorAtualizacao.URL_REPOSITORIO),
        )
        self.btn_github.pack(side="left", padx=6)

        self.btn_verificar_update = self._fabrica.criar_botao(
            frame_acoes,
            "btn_verificar_atualizacao",
            self._iniciar_verificacao_atualizacao,
            estilo="secundario",
        )
        self.btn_verificar_update.pack(side="left", padx=6)

        self.lbl_status_update = ctk.CTkLabel(
            aba,
            text="",
            font=(self._fabrica.fonte_ui, 11),
            text_color=CORES["texto_secundario"],
        )
        self.lbl_status_update.pack(pady=(2, 4))

        self.btn_creditos_autor = ctk.CTkButton(
            aba,
            text=I18n.t("lbl_creditos_autor"),
            font=(self._fabrica.fonte_ui, 11, "underline"),
            fg_color="transparent",
            hover_color=CORES["bg_card_hover"],
            text_color=CORES["destaque_azul"],
            corner_radius=self._fabrica.raio_card,
            height=26,
            command=lambda: webbrowser.open_new_tab(VerificadorAtualizacao.URL_PERFIL_AUTOR),
        )
        self.btn_creditos_autor.pack(pady=(4, 2))

        self.lbl_licenca = ctk.CTkLabel(
            aba,
            text=I18n.t("lbl_licenca"),
            font=(self._fabrica.fonte_ui, 10),
            text_color=CORES["texto_escuro"],
        )
        self.lbl_licenca.pack(side="bottom", pady=12)

    def _iniciar_verificacao_atualizacao(self):
        """Despacha a consulta da API do GitHub em thread de fundo sem bloquear a UI."""
        self.btn_verificar_update.configure(state="disabled")
        self.lbl_status_update.configure(
            text=I18n.t("lbl_verificando_atualizacao"),
            text_color=CORES["texto_secundario"],
        )

        def _executar():
            resultado = VerificadorAtualizacao.verificar()
            self._modal_pai.after(0, lambda: self._exibir_resultado_atualizacao(resultado))

        threading.Thread(target=_executar, daemon=True).start()

    def _exibir_resultado_atualizacao(self, resultado):
        """Renderiza a resposta da checagem de versão de forma thread-safe."""
        if not self._modal_pai.winfo_exists():
            return

        if not resultado.sucesso:
            self.btn_verificar_update.configure(
                state="normal",
                text=I18n.t("btn_verificar_atualizacao"),
                command=self._iniciar_verificacao_atualizacao,
            )
            self.lbl_status_update.configure(
                text=I18n.t("lbl_erro_atualizacao"),
                text_color=CORES["destaque_vermelho"],
            )
            return

        if resultado.atualizacao_disponivel:
            self.lbl_status_update.configure(
                text=I18n.t("lbl_nova_versao_disponivel").format(resultado.versao_remota, resultado.versao_atual),
                text_color=CORES["destaque_verde"],
            )
            acao = (
                (lambda r=resultado: self._aplicar_atualizacao_onedir(r))
                if getattr(resultado, "pode_auto_atualizar", False)
                else (lambda: webbrowser.open_new_tab(resultado.url_download))
            )
            self.btn_verificar_update.configure(
                state="normal",
                text=I18n.t("btn_baixar_atualizacao").format(resultado.versao_remota),
                fg_color=CORES["destaque_verde"],
                hover_color=CORES["destaque_verde_hover"],
                text_color=CORES.get("btn_iniciar_txt", "#ffffff"),
                command=acao,
            )
            return

        self.btn_verificar_update.configure(
            state="normal",
            text=I18n.t("btn_verificar_atualizacao"),
            command=self._iniciar_verificacao_atualizacao,
        )
        self.lbl_status_update.configure(
            text=I18n.t("lbl_atualizado").format(resultado.versao_atual),
            text_color=CORES["destaque_verde"],
        )

    def _aplicar_atualizacao_onedir(self, resultado) -> None:
        """Baixa, valida SHA-256 em segundo plano e dispara substituicao --onedir."""
        import os
        import sys

        self.btn_verificar_update.configure(state="disabled")
        pasta_app = os.path.dirname(os.path.abspath(sys.executable))

        def _worker():
            try:
                VerificadorAtualizacao.aplicar_atualizacao_onedir(
                    resultado,
                    diretorio_app=pasta_app,
                    usar_script_externo=True,
                )
                self._modal_pai.after(0, lambda: self._modal_pai.master.destroy())
            except Exception:
                self._modal_pai.after(0, lambda: webbrowser.open_new_tab(resultado.url_download))

        threading.Thread(target=_worker, daemon=True).start()

    def redefinir_textos(self):
        """Atualiza dinamicamente os textos da aba após alteração de idioma."""
        self.lbl_sobre_versao.configure(text=InfoVersao.formatar_rotulo_sobre(I18n.t("lbl_versao")))
        self.lbl_sobre_desc.configure(text=I18n.t("desc_sobre"))
        self.btn_github.configure(text=I18n.t("btn_github"))
        if self.btn_verificar_update.cget("state") == "normal":
            self.btn_verificar_update.configure(text=I18n.t("btn_verificar_atualizacao"))
        self.btn_creditos_autor.configure(text=I18n.t("lbl_creditos_autor"))
        self.lbl_licenca.configure(text=I18n.t("lbl_licenca"))
