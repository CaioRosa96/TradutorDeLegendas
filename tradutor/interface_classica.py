from tkinter import filedialog, messagebox
from typing import TYPE_CHECKING

import customtkinter as ctk

from .estrategias.fabrica import FabricaProcessadores
from .i18n import I18n
from .idiomas import Idiomas
from .som import tocar_som_conclusao
from .ui.sincronizador_thread import SincronizadorModalThread
from .versao import InfoVersao

try:
    from tkinterdnd2 import DND_FILES, TkinterDnD
    HAS_DND = True
except ImportError:
    HAS_DND = False

if TYPE_CHECKING:
    class _BaseDnD:
        pass
else:
    _BaseDnD = TkinterDnD.DnDWrapper if HAS_DND else object


class InterfaceGrafica(ctk.CTk, _BaseDnD):
    """View layer: Interface gráfica pura.

    Responsável exclusivamente por renderizar widgets, capturar
    inputs do usuário e exibir feedback. Toda lógica de negócio
    é delegada ao Controller.
    """

    def __init__(self):
        super().__init__()
        if HAS_DND:
            self.TkdndVersion = TkinterDnD._require(self)
        self.title(InfoVersao.titulo_janela("Tradutor Automático de Legendas"))
        self.geometry("750x550")

        self._controller = None
        self.files = []

        self._build_ui()
        self.protocol("WM_DELETE_WINDOW", self._on_closing_request)

    def set_controller(self, controller):
        """Injeta o controller após construção."""
        self._controller = controller

    # ── Construção de Widgets ──────────────────────────────────────────────

    def _build_ui(self):
        self.lbl_title = ctk.CTkLabel(
            self, text="Tradutor de Legendas", font=("Roboto", 24, "bold")
        )
        self.lbl_title.pack(pady=(20, 10))

        # Configura a janela inteira como área de soltar arquivos (Drag & Drop)
        if HAS_DND:
            self.drop_target_register(DND_FILES)
            self.dnd_bind('<<Drop>>', self._on_files_dropped)
            texto_botao = "Selecionar ou Arrastar Vídeos/Legendas para cá"
        else:
            texto_botao = "Selecionar Vídeos ou Legendas"

        self.btn_select = ctk.CTkButton(
            self, text=texto_botao,
            command=self._select_files, width=350, height=40, font=("Roboto", 14)
        )
        self.btn_select.pack(pady=10)

        self.lbl_files = ctk.CTkLabel(
            self, text="Nenhum arquivo selecionado", text_color="gray"
        )
        self.lbl_files.pack(pady=5)

        self._build_options_frame()

        self.progressbar = ctk.CTkProgressBar(self, width=600)
        self.progressbar.set(0)
        self.progressbar.pack(pady=10)

        self.textbox = ctk.CTkTextbox(self, width=650, height=250, state="disabled")
        self.textbox.pack(pady=10)

        self._build_action_buttons()

    def _build_options_frame(self):
        self.frame_options = ctk.CTkFrame(self)
        self.frame_options.pack(pady=10, padx=20)

        ctk.CTkLabel(
            self.frame_options, text="Idioma Preferido p/ MKV (ex: eng, jpn):"
        ).pack(side="left", padx=(10, 5), pady=5)

        rotulo_auto = Idiomas.rotular_origem("auto")
        self.combo_lang = ctk.CTkOptionMenu(self.frame_options, values=[rotulo_auto], width=160)
        self.combo_lang.set(rotulo_auto)
        self.combo_lang.pack(side="left", padx=(0, 10), pady=5)

        ctk.CTkLabel(
            self.frame_options, text="Destino:"
        ).pack(side="left", padx=(10, 5), pady=5)

        opcoes_destino = Idiomas.opcoes_destino_exibicao()
        self.combo_lang_dest = ctk.CTkOptionMenu(
            self.frame_options,
            values=opcoes_destino,
            width=160
        )
        self.combo_lang_dest.set("Português (pt)")
        self.combo_lang_dest.pack(side="left", padx=(0, 10), pady=5)

        self.var_manter_legenda = ctk.BooleanVar(value=False)
        ctk.CTkCheckBox(
            self.frame_options, text="Manter legenda externa",
            variable=self.var_manter_legenda
        ).pack(side="left", padx=(10, 0), pady=5)

    def _build_action_buttons(self):
        self.frame_botoes = ctk.CTkFrame(self, fg_color="transparent")
        self.frame_botoes.pack(pady=10)

        self.btn_run = ctk.CTkButton(
            self.frame_botoes, text="INICIAR TRADUÇÃO",
            command=self._on_start_clicked, state="disabled",
            fg_color="green", hover_color="darkgreen", width=250
        )
        self.btn_run.pack(side="left", padx=5)

        self.btn_cancelar = ctk.CTkButton(
            self.frame_botoes, text="✖ Cancelar",
            command=self._on_cancel_clicked,
            fg_color="#c0392b", hover_color="#96281b", width=120
        )

        self.btn_novos = ctk.CTkButton(
            self.frame_botoes, text="🔄 Traduzir Outros Arquivos",
            command=self._voltar_para_selecao,
            fg_color="#2980b9", hover_color="#1f6da0", width=220
        )
        self.btn_encerrar = ctk.CTkButton(
            self.frame_botoes, text="✖ Encerrar Aplicativo",
            command=self._on_closing_request,
            fg_color="#c0392b", hover_color="#96281b", width=220
        )

    # ── Ações do Usuário ──────────────────────────────────────────────────

    def _select_files(self):
        padroes_video = " ".join(f"*{ext}" for ext in FabricaProcessadores.EXTENSOES_VIDEO)
        padroes_legenda = " ".join(f"*{ext}" for ext in FabricaProcessadores.EXTENSOES_LEGENDA)
        files = filedialog.askopenfilenames(
            title="Selecione os vídeos ou arquivos de legenda",
            filetypes=[
                ("Todos Suportados", f"{padroes_video} {padroes_legenda}"),
                ("Vídeos", padroes_video),
                ("Legendas", padroes_legenda),
            ]
        )
        if files:
            self.files = list(files)
            self.lbl_files.configure(
                text=f"{len(self.files)} arquivo(s) selecionado(s)", text_color="white"
            )
            self.btn_run.configure(state="normal")
            if self._controller:
                self._controller.on_files_selected(self.files)

    def _on_files_dropped(self, event):
        """Callback executado quando o usuário arrasta e solta arquivos."""
        if not HAS_DND:
            return

        arquivos = self.tk.splitlist(event.data)
        extensoes_validas = FabricaProcessadores.EXTENSOES_VIDEO + FabricaProcessadores.EXTENSOES_LEGENDA
        arquivos_validos = [f for f in arquivos if f.lower().endswith(extensoes_validas)]

        if arquivos_validos:
            self.files = arquivos_validos
            self.lbl_files.configure(
                text=f"{len(self.files)} arquivo(s) arrastado(s)", text_color="#f39c12"
            )
            self.btn_run.configure(state="normal")
            if self._controller:
                self._controller.on_files_selected(self.files)
        else:
            messagebox.showwarning("Aviso", "Nenhum arquivo válido suportado (MKV/MP4/WEBM/AVI/WMV/ASS/SRT/TXT).")

    def _on_start_clicked(self):
        if self._controller:
            idioma_origem = Idiomas.nome_para_codigo_origem(self.combo_lang.get())
            idioma_destino = Idiomas.nome_para_codigo_destino(self.combo_lang_dest.get())
            manter = self.var_manter_legenda.get()
            self._controller.start_translation(self.files, idioma_origem, idioma_destino, manter)

    def _on_cancel_clicked(self):
        if self._controller:
            self._controller.cancel_translation()
            self.btn_cancelar.configure(state="disabled", text="Cancelando...")

    def _on_closing_request(self):
        if self._controller:
            self._controller.on_closing()
        else:
            self.destroy()

    # ── Métodos Públicos (chamados pelo Controller/Model via callbacks) ────

    def prepare_for_processing(self):
        """Prepara a UI para o início do processamento."""
        self.btn_run.pack_forget()
        self.btn_cancelar.configure(state="normal", text="✖ Cancelar")
        self.btn_cancelar.pack(side="left", padx=5)
        self.btn_select.configure(state="disabled")
        self.progressbar.set(0)
        self.textbox.configure(state="normal")
        self.textbox.delete("0.0", "end")
        self.textbox.configure(state="disabled")

    def update_language_options(self, langs):
        """Atualiza a lista de idiomas após varredura dos MKVs."""
        def _update():
            codigos = ["auto"] + langs
            rotulos = [Idiomas.rotular_origem(c) for c in codigos]
            self.combo_lang.configure(values=rotulos)
            if len(langs) == 1:
                self.combo_lang.set(Idiomas.rotular_origem(langs[0]))
            else:
                self.combo_lang.set(Idiomas.rotular_origem("auto"))
        self.after(0, _update)

    def log(self, msg):
        """Adiciona uma mensagem ao log da interface (thread-safe)."""
        def _update():
            self.textbox.configure(state="normal")
            self.textbox.insert("end", str(msg) + "\n")
            self.textbox.see("end")
            self.textbox.configure(state="disabled")
        self.after(0, _update)

    def update_progress(self, current, total):
        """Atualiza a barra de progresso (thread-safe)."""
        if total > 0:
            self.after(0, lambda: self.progressbar.set(current / total))

    def ask_overwrite(self, nomes_arquivos):
        """Pergunta ao usuário se deseja sobrescrever arquivos existentes (thread-safe)."""
        def _ask(responder):
            r = messagebox.askyesno(
                "Arquivo já existe",
                f"O(s) arquivo(s) abaixo já existe(m):\n\n{nomes_arquivos}\n\nDeseja sobrescrever?"
            )
            responder(r)

        return SincronizadorModalThread.executar_dialogo(self, _ask, valor_padrao=False)

    def on_processing_finished(self):
        """Atualiza a UI após o término do processamento."""
        def _update_ui():
            self.btn_run.pack_forget()
            self.btn_cancelar.pack_forget()
            self.btn_novos.pack(side="left", padx=10)
            self.btn_encerrar.pack(side="left", padx=10)
            self.btn_select.configure(state="normal")
            self.files = []
            self.lbl_files.configure(
                text="✅ Concluído! Escolha uma opção abaixo.", text_color="#2ecc71"
            )
            tocar_som_conclusao()
        self.after(0, _update_ui)

    def _voltar_para_selecao(self):
        """Reseta a interface para o estado inicial e abre o seletor de arquivos."""
        self.btn_novos.pack_forget()
        self.btn_encerrar.pack_forget()
        self.btn_cancelar.pack_forget()
        self.btn_run.pack(side="left", padx=5)
        self.btn_run.configure(state="disabled")
        self.lbl_files.configure(text="Nenhum arquivo selecionado", text_color="gray")
        self.progressbar.set(0)
        rotulo_auto = Idiomas.rotular_origem("auto")
        self.combo_lang.configure(values=[rotulo_auto])
        self.combo_lang.set(rotulo_auto)
        self.combo_lang_dest.set("Português (pt)")
        self.textbox.configure(state="normal")
        self.textbox.delete("0.0", "end")
        self.textbox.configure(state="disabled")
        self._select_files()

    def perguntar_atualizacao(self, versao_remota: str, versao_atual: str, url_download: str):
        """Exibe diálogo amigável perguntando se o usuário deseja atualizar para a versão mais recente."""
        def _exibir():
            titulo = I18n.t("msg_atualizacao_titulo")
            corpo = I18n.t("msg_atualizacao_corpo").format(versao_remota, versao_atual)
            if messagebox.askyesno(titulo, corpo):
                import webbrowser
                webbrowser.open_new_tab(url_download)

        self.after(500, _exibir)
