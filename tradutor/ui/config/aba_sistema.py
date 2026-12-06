"""Aba de configurações de sistema (MKVToolNix, conflitos, formato de vídeo e cache)."""

from tkinter import filedialog, messagebox

import customtkinter as ctk

from ...config import GerenciadorConfig
from ...config_usuario import PreferenciasUsuario
from ...i18n import I18n
from ...instalador_dependencias import InstaladorDependencias
from ..modal_dependencias import ModalDependencias
from ..tema import CORES
from .componentes import FabricaComponentesConfig


class AbaSistemaConfig:
    """Gerencia os controles da aba Sistema no modal de configurações."""

    def __init__(
        self,
        aba: ctk.CTkBaseClass,
        modal_pai: ctk.CTkToplevel,
        fabrica: FabricaComponentesConfig,
        cache,
    ):
        self._modal_pai = modal_pai
        self._fabrica = fabrica
        self._cache = cache
        self.politicas_map = {
            "perguntar": "opt_perguntar",
            "sobrescrever": "opt_sobrescrever",
            "pular": "opt_pular",
        }
        self.formatos_map = {
            "perguntar": "opt_formato_perguntar",
            "converter_mkv": "opt_formato_mkv",
            "manter_original": "opt_formato_original",
        }
        self._construir(aba)

    def _construir(self, aba: ctk.CTkBaseClass):
        self.lbl_sec_sis = self._fabrica.criar_label_secao(aba, "sec_sistema")

        frame_mkv = self._fabrica.criar_frame_card(aba)
        self.lbl_mkv_status = ctk.CTkLabel(
            frame_mkv,
            text=self._obter_texto_status_mkv(),
            font=(self._fabrica.fonte_ui, 11),
            justify="left",
            wraplength=310,
        )
        self.atualizar_visual_status_mkv()
        self.lbl_mkv_status.pack(side="left", padx=12, pady=10)

        self.btn_mkv_config = self._fabrica.criar_botao(
            frame_mkv, "btn_mkv_configurar", self._abrir_modal_dependencias, width=115
        )
        self.btn_mkv_config.pack(side="right", padx=(4, 12), pady=10)

        self.btn_mkv_pasta = self._fabrica.criar_botao(
            frame_mkv, "btn_mkv_alterar_pasta", self._selecionar_pasta_mkv_manual, estilo="secundario", width=115
        )
        self.btn_mkv_pasta.pack(side="right", padx=4, pady=10)

        frame_sob = self._fabrica.criar_frame_card(aba)
        self.lbl_conflito_tit = ctk.CTkLabel(
            frame_sob,
            text=I18n.t("lbl_conflito"),
            font=(self._fabrica.fonte_ui, 11),
            text_color=CORES["texto_principal"],
        )
        self.lbl_conflito_tit.pack(side="left", padx=12, pady=10)

        chave_atual_pol = PreferenciasUsuario.obter("politica_sobrescrita", "perguntar")
        self.cmb_politica = self._fabrica.criar_dropdown(
            frame_sob,
            [I18n.t(v) for v in self.politicas_map.values()],
            self._ao_alterar_politica,
            I18n.t(self.politicas_map.get(chave_atual_pol, "opt_perguntar")),
        )
        self.cmb_politica.pack(side="right", padx=12, pady=10)

        frame_fmt = self._fabrica.criar_frame_card(aba)
        self.lbl_formato_tit = ctk.CTkLabel(
            frame_fmt,
            text=I18n.t("lbl_formato_saida_video"),
            font=(self._fabrica.fonte_ui, 11),
            text_color=CORES["texto_principal"],
        )
        self.lbl_formato_tit.pack(side="left", padx=12, pady=10)

        chave_atual_fmt = PreferenciasUsuario.obter("formato_saida_video", "perguntar")
        self.cmb_formato_saida = self._fabrica.criar_dropdown(
            frame_fmt,
            [I18n.t(v) for v in self.formatos_map.values()],
            self._ao_alterar_formato_saida,
            I18n.t(self.formatos_map.get(chave_atual_fmt, "opt_formato_perguntar")),
        )
        self.cmb_formato_saida.pack(side="right", padx=12, pady=10)

        frame_cache = self._fabrica.criar_frame_card(aba)
        self.lbl_cache_info = ctk.CTkLabel(
            frame_cache,
            text=self._obter_texto_cache(),
            font=(self._fabrica.fonte_ui, 11),
            text_color=CORES["texto_principal"],
            justify="left",
        )
        self.lbl_cache_info.pack(side="left", padx=12, pady=12)

        self.btn_limpar_cache = self._fabrica.criar_botao(
            frame_cache, "btn_limpar_cache", self._confirmar_limpeza_cache, estilo="perigo", width=120
        )
        self.btn_limpar_cache.pack(side="right", padx=12, pady=12)

    @staticmethod
    def _obter_texto_status_mkv() -> str:
        """Formata o texto de status do binário MKVToolNix."""
        if GerenciadorConfig.check_dependencies():
            return I18n.t("lbl_mkv_status_ok").format(GerenciadorConfig.get_mkvtoolnix_path())
        return I18n.t("lbl_mkv_status_ausente")

    def atualizar_visual_status_mkv(self):
        """Atualiza a cor e o rótulo do status do MKVToolNix."""
        ok = GerenciadorConfig.check_dependencies()
        self.lbl_mkv_status.configure(
            text=self._obter_texto_status_mkv(),
            text_color=CORES["destaque_verde"] if ok else CORES["destaque_vermelho"],
        )

    def _selecionar_pasta_mkv_manual(self):
        """Permite ao usuário localizar manualmente o diretório do MKVToolNix."""
        pasta = filedialog.askdirectory(parent=self._modal_pai, title=I18n.t("btn_dep_outra_pasta"))
        if pasta:
            sucesso, _ = InstaladorDependencias.definir_pasta_existente(pasta)
            if not sucesso:
                messagebox.showwarning(I18n.t("aviso_titulo"), I18n.t("lbl_dep_pasta_invalida"), parent=self._modal_pai)
            self.atualizar_visual_status_mkv()

    def _abrir_modal_dependencias(self):
        """Abre o instalador/configurador assistido de dependências."""
        ModalDependencias(self._modal_pai, ao_decidir_cb=lambda _: self.atualizar_visual_status_mkv())

    def _obter_texto_cache(self) -> str:
        """Retorna resumo de volume do banco de dados de cache SQLite."""
        msg_corpo = I18n.t("lbl_traducoes_salvas").format(
            self._cache.contar_traducoes(),
            self._cache.obter_tamanho_bytes() / 1024,
        )
        return f"{I18n.t('lbl_cache_banco')}\n{msg_corpo}"

    @staticmethod
    def _encontrar_chave_mapa(mapa: dict[str, str], valor_visivel: str) -> str | None:
        """Resolve a chave de configuração a partir da string localizada do combobox."""
        return next((k for k, v in mapa.items() if I18n.t(v) == valor_visivel), None)

    def _ao_alterar_politica(self, valor_visivel: str):
        chave = self._encontrar_chave_mapa(self.politicas_map, valor_visivel)
        if chave:
            PreferenciasUsuario.definir("politica_sobrescrita", chave)

    def _ao_alterar_formato_saida(self, valor_visivel: str):
        chave = self._encontrar_chave_mapa(self.formatos_map, valor_visivel)
        if chave:
            PreferenciasUsuario.definir("formato_saida_video", chave)

    def _confirmar_limpeza_cache(self):
        """Solicita confirmação e executa a limpeza total do cache SQLite."""
        if messagebox.askyesno(I18n.t("btn_limpar_cache"), I18n.t("msg_confirmar_limpar_cache"), parent=self._modal_pai):
            self._cache.limpar_tudo()
            self.lbl_cache_info.configure(text=self._obter_texto_cache())
            messagebox.showinfo("OK", I18n.t("msg_cache_sucesso"), parent=self._modal_pai)

    def redefinir_textos(self):
        """Atualiza dinamicamente todos os rótulos e opções localizadas da aba."""
        self.lbl_sec_sis.configure(text=I18n.t("sec_sistema"))
        self.atualizar_visual_status_mkv()
        self.btn_mkv_pasta.configure(text=I18n.t("btn_mkv_alterar_pasta"))
        self.btn_mkv_config.configure(text=I18n.t("btn_mkv_configurar"))

        self.lbl_conflito_tit.configure(text=I18n.t("lbl_conflito"))
        self.cmb_politica.configure(values=[I18n.t(v) for v in self.politicas_map.values()])
        chave_atual_pol = PreferenciasUsuario.obter("politica_sobrescrita", "perguntar")
        self.cmb_politica.set(I18n.t(self.politicas_map.get(chave_atual_pol, "opt_perguntar")))

        self.lbl_formato_tit.configure(text=I18n.t("lbl_formato_saida_video"))
        self.cmb_formato_saida.configure(values=[I18n.t(v) for v in self.formatos_map.values()])
        chave_atual_fmt = PreferenciasUsuario.obter("formato_saida_video", "perguntar")
        self.cmb_formato_saida.set(I18n.t(self.formatos_map.get(chave_atual_fmt, "opt_formato_perguntar")))

        self.lbl_cache_info.configure(text=self._obter_texto_cache())
        self.btn_limpar_cache.configure(text=I18n.t("btn_limpar_cache"))
