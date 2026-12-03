"""Componente visual modular para aceleração GPU (Vulkan/CUDA) e download sob demanda."""
from __future__ import annotations

import threading
import customtkinter as ctk

from ..config_usuario import PreferenciasUsuario
from ..i18n import I18n
from ..transcritores.hardware_gpu import DetectorHardwareGPU, InfoGPU
from ..transcritores.repositorio_runtime_gpu import RepositorioRuntimeGpu
from .tema import CORES
from .whisper_gpu_presenter import WhisperGpuPresenter


class PainelGpuWhisper(ctk.CTkFrame):
    """Subpainel reutilizável para seleção de aceleração (Auto/GPU/CPU) e runtime Vulkan."""

    MODOS_MAP = {
        "auto": "opt_whisper_acc_auto",
        "gpu": "opt_whisper_acc_gpu",
        "cpu": "opt_whisper_acc_cpu",
    }

    def __init__(self, master, obter_modelo_cb, ao_mudar_estado_cb=None):
        super().__init__(master, fg_color="transparent")
        self._obter_modelo_cb = obter_modelo_cb
        self._ao_mudar_estado_cb = ao_mudar_estado_cb
        self._info_gpu: InfoGPU | None = None
        self._baixando_runtime = False
        self._cancelado = False
        self._destruido = False
        self._after_telemetria_id = None
        self._construir()
        self.bind("<Destroy>", self._ao_destruir, add="+")
        self._after_telemetria_id = self.after(25, self._disparar_telemetria_inicial)

    def _construir(self):
        fonte_ui = CORES.get("fonte_ui", "Segoe UI")
        raio_card = CORES.get("raio_card", 2)

        linha_modo = ctk.CTkFrame(self, fg_color="transparent")
        linha_modo.pack(fill="x", padx=12, pady=(0, 4))

        self.lbl_aceleracao = ctk.CTkLabel(
            linha_modo,
            text=I18n.t("lbl_aceleracao_whisper"),
            font=(fonte_ui, 10),
            text_color=CORES["texto_secundario"],
        )
        self.lbl_aceleracao.pack(side="left")

        modo_atual = PreferenciasUsuario.obter("aceleracao_whisper", "auto")
        self.cmb_aceleracao = ctk.CTkOptionMenu(
            linha_modo,
            values=[I18n.t(v) for v in self.MODOS_MAP.values()],
            command=self._ao_selecionar_modo,
            fg_color=CORES["combo_bg"],
            button_color=CORES["combo_btn"],
            button_hover_color=CORES["bg_card_hover"],
            dropdown_fg_color=CORES["combo_bg"],
            dropdown_text_color=CORES["texto_principal"],
            dropdown_hover_color=CORES["bg_card_hover"],
            text_color=CORES["texto_principal"],
            font=(fonte_ui, 10),
            dropdown_font=(fonte_ui, 10),
            corner_radius=raio_card,
            height=24,
            width=185,
        )
        self.cmb_aceleracao.set(I18n.t(self.MODOS_MAP.get(modo_atual, "opt_whisper_acc_auto")))
        self.cmb_aceleracao.pack(side="right")

        linha_status = ctk.CTkFrame(self, fg_color="transparent")
        linha_status.pack(fill="x", padx=12, pady=(0, 4))

        self.lbl_gpu_status = ctk.CTkLabel(
            linha_status,
            text=I18n.t("lbl_gpu_detectando"),
            font=(fonte_ui, 10),
            text_color=CORES["texto_secundario"],
            justify="left",
            wraplength=390,
        )
        self.lbl_gpu_status.pack(side="left", fill="x", expand=True)

        self.btn_baixar_runtime = ctk.CTkButton(
            linha_status,
            text=I18n.t("btn_baixar_runtime_gpu"),
            font=(fonte_ui, 10, "bold"),
            fg_color=CORES["destaque_azul"],
            hover_color=CORES["destaque_azul_hover"],
            text_color=CORES.get("btn_destaque_txt", "#ffffff"),
            corner_radius=raio_card,
            height=24,
            width=155,
            command=self.iniciar_download_runtime,
        )

        self.barra_runtime = ctk.CTkProgressBar(
            self,
            height=4,
            corner_radius=0,
            fg_color=CORES.get("progressbar_bg", CORES["bg_sidebar"]),
            progress_color=CORES["destaque_azul"],
        )
        self.barra_runtime.set(0)

    def _ao_destruir(self, event=None):
        """Cancela agendamentos pendentes e evita chamadas Tcl após destruição do widget."""
        if event is not None and event.widget is not self:
            return
        self._destruido = True
        self._cancelado = True
        if self._after_telemetria_id is not None:
            try:
                self.after_cancel(self._after_telemetria_id)
            except Exception:
                pass
            self._after_telemetria_id = None

    def _disparar_telemetria_inicial(self):
        self._after_telemetria_id = None
        if not self._destruido:
            self.atualizar_telemetria_async()

    def cancelar_download(self):
        """Sinaliza cancelamento cooperativo de download de runtime GPU em andamento."""
        self._cancelado = True

    def _ao_selecionar_modo(self, valor_visivel: str):
        chave = next((k for k, v in self.MODOS_MAP.items() if I18n.t(v) == valor_visivel), "auto")
        PreferenciasUsuario.definir("aceleracao_whisper", chave)
        self.atualizar_estado_visual()
        if self._ao_mudar_estado_cb:
            self._ao_mudar_estado_cb()

    def atualizar_telemetria_async(self):
        """Detecta GPU e VRAM livre em segundo plano sem bloquear a interface."""
        if self._destruido:
            return

        def _worker():
            if self._destruido:
                return
            info = DetectorHardwareGPU.detectar()
            if self._destruido:
                return

            def _aplicar():
                try:
                    if self._destruido or not self.winfo_exists():
                        return
                    self._info_gpu = info
                    self.atualizar_estado_visual()
                except Exception:
                    pass

            try:
                if not self._destruido:
                    self.after(0, _aplicar)
            except Exception:
                pass

        threading.Thread(target=_worker, daemon=True).start()

    def atualizar_estado_visual(self):
        """Recalcula o texto de status GPU e visibilidade do botão de runtime Vulkan."""
        if self._baixando_runtime or self._info_gpu is None:
            return

        modelo_id = self._obter_modelo_cb()
        modo = PreferenciasUsuario.obter("aceleracao_whisper", "auto")
        backend_pref = PreferenciasUsuario.obter("backend_gpu_whisper", "auto")
        runtime_ok = RepositorioRuntimeGpu.esta_runtime_instalado(backend_pref)

        estado = WhisperGpuPresenter.avaliar(modelo_id, modo, self._info_gpu, runtime_ok)
        texto = I18n.t(estado.chave_status).format(*estado.args_status)
        self.lbl_gpu_status.configure(
            text=texto,
            text_color=CORES.get(estado.token_cor, CORES["texto_secundario"]),
            wraplength=365 if estado.exibir_botao_runtime else 520,
        )
        if estado.exibir_botao_runtime:
            self.btn_baixar_runtime.pack(side="right", padx=(8, 0))
        else:
            self.btn_baixar_runtime.pack_forget()

    def iniciar_download_runtime(self):
        """Baixa e valida o runtime Vulkan (~15-25 MB) em thread de trabalho."""
        if self._baixando_runtime:
            return
        self._baixando_runtime = True
        self._cancelado = False
        self.btn_baixar_runtime.configure(state="disabled")
        self.cmb_aceleracao.configure(state="disabled")
        self.barra_runtime.set(0)
        self.barra_runtime.pack(fill="x", padx=12, pady=(0, 4))

        def _progresso(baixados: int, total: int):
            frac = min(max(baixados / total, 0.0), 1.0)
            pct = int(frac * 100)
            mb_b = baixados / (1024 * 1024)
            mb_t = total / (1024 * 1024)
            msg = I18n.t("lbl_baixando_runtime_gpu").format(pct, mb_b, mb_t)

            def _ui():
                if not self._destruido and self.winfo_exists():
                    self.barra_runtime.set(frac)
                    self.lbl_gpu_status.configure(text=msg, text_color=CORES["destaque_azul"])

            try:
                if not self._destruido:
                    self.after(0, _ui)
            except Exception:
                pass

        def _worker():
            try:
                RepositorioRuntimeGpu.baixar_runtime_gpu(
                    "vulkan",
                    progresso_cb=_progresso,
                    cancelado_cb=lambda: self._cancelado,
                )

                def _sucesso():
                    self._baixando_runtime = False
                    if self._destruido or not self.winfo_exists():
                        return
                    self.barra_runtime.pack_forget()
                    self.cmb_aceleracao.configure(state="normal")
                    self.btn_baixar_runtime.configure(state="normal")
                    self.atualizar_estado_visual()
                    if self._ao_mudar_estado_cb:
                        self._ao_mudar_estado_cb()

                if not self._destruido:
                    self.after(0, _sucesso)
            except Exception as exc:
                chave_err, args_err = WhisperGpuPresenter.resolver_erro_download(exc)

                def _falha():
                    self._baixando_runtime = False
                    if self._destruido or not self.winfo_exists():
                        return
                    self.barra_runtime.pack_forget()
                    self.cmb_aceleracao.configure(state="normal")
                    self.btn_baixar_runtime.configure(state="normal")
                    self.lbl_gpu_status.configure(
                        text=I18n.t(chave_err).format(*args_err),
                        text_color=CORES["destaque_vermelho"],
                        wraplength=365 if self.btn_baixar_runtime.winfo_ismapped() else 520,
                    )

                if not self._destruido:
                    self.after(0, _falha)

        threading.Thread(target=_worker, daemon=True).start()

    def redefinir_textos(self):
        """Atualiza dinamicamente textos e opções localizadas do painel GPU."""
        self.lbl_aceleracao.configure(text=I18n.t("lbl_aceleracao_whisper"))
        self.cmb_aceleracao.configure(values=[I18n.t(v) for v in self.MODOS_MAP.values()])
        modo_atual = PreferenciasUsuario.obter("aceleracao_whisper", "auto")
        self.cmb_aceleracao.set(I18n.t(self.MODOS_MAP.get(modo_atual, "opt_whisper_acc_auto")))
        self.btn_baixar_runtime.configure(text=I18n.t("btn_baixar_runtime_gpu"))
        self.atualizar_estado_visual()
