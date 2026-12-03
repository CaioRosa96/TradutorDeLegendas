import os
import time
import threading

from .cache import CacheTraducoes
from .config import GerenciadorConfig
from .config_usuario import PreferenciasUsuario
from .contratos import ConfiguracaoPipeline, InteracaoUsuarioPort
from .estrategias import FabricaProcessadores
from .idiomas import Idiomas
from .logger import app_logger
from .tradutores import ExcecaoAutenticacaoProvedor, ExcecaoDisjuntorAberto, FabricaTradutores


class OrquestradorTraducoes:
    """Model layer: Orquestra o pipeline completo de tradução de arquivos.

    Não conhece a interface gráfica. Comunica-se exclusivamente
    através de callbacks injetados via set_callbacks().
    """

    def __init__(self):
        self._callbacks = {}
        self._is_running = False
        self._lock_execucao = threading.Lock()
        self.arquivo_em_processamento = None

    @property
    def is_running(self) -> bool:
        """Indica se há um lote em execução no momento."""
        return self._is_running

    def set_callbacks(
        self,
        log_cb,
        progress_cb,
        ask_overwrite_cb,
        finish_cb,
        ask_whisper_cb=None,
        ask_output_format_cb=None,
        ask_dependencies_cb=None,
    ):
        """Registra os callbacks de comunicação com a camada de apresentação."""
        def custom_log(msg):
            # Salva silenciosamente em arquivo
            app_logger.info(msg)
            # Envia para a interface gráfica
            log_cb(msg)

        self._callbacks['log'] = custom_log
        self._callbacks['progress'] = progress_cb
        self._callbacks['ask_overwrite'] = ask_overwrite_cb
        self._callbacks['finish'] = finish_cb
        self._callbacks['ask_whisper'] = ask_whisper_cb
        self._callbacks['ask_output_format'] = ask_output_format_cb
        self._callbacks['ask_dependencies'] = ask_dependencies_cb

    def set_porta_interacao(self, porta: InteracaoUsuarioPort):
        """Registra uma implementação formal da porta InteracaoUsuarioPort."""
        self.set_callbacks(
            log_cb=porta.log,
            progress_cb=porta.progresso,
            ask_overwrite_cb=porta.confirmar_sobrescrita,
            finish_cb=porta.ao_concluir,
            ask_whisper_cb=porta.autorizar_whisper,
            ask_output_format_cb=porta.escolher_formato_saida,
            ask_dependencies_cb=porta.solicitar_dependencias,
        )

    def start(
        self,
        files,
        idioma_origem: str | None = None,
        idioma_destino: str | None = None,
        manter_legenda: bool | None = None,
        config: ConfiguracaoPipeline | None = None,
    ) -> bool:
        """Inicia o processamento em lote em uma thread separada, impedindo execuções duplicadas."""
        if config is not None:
            idioma_origem = idioma_origem or config.idioma_origem
            idioma_destino = idioma_destino or config.idioma_destino
            if manter_legenda is None:
                manter_legenda = config.manter_legenda_externa

        idioma_origem = idioma_origem or "auto"
        idioma_destino = idioma_destino or "pt"
        manter_legenda = bool(manter_legenda)

        with self._lock_execucao:
            if self._is_running:
                return False
            self._is_running = True

        copia_fila = list(files) if files else []
        threading.Thread(
            target=self._process_files,
            args=(copia_fila, idioma_origem, idioma_destino, manter_legenda),
            kwargs={"config": config} if config is not None else {},
            daemon=True,
        ).start()
        return True

    def stop(self):
        """Sinaliza para interromper o processamento."""
        self._is_running = False

    def remover_arquivo_fila(self, caminho: str) -> bool:
        """Remove cooperativamente um arquivo pendente da fila de processamento em lote."""
        with self._lock_execucao:
            if hasattr(self, "_fila_trabalho") and self._fila_trabalho:
                norm = os.path.abspath(caminho)
                for item in list(self._fila_trabalho):
                    if os.path.abspath(item) == norm:
                        self._fila_trabalho.remove(item)
                        return True
        return False

    def _process_files(
        self,
        files,
        idioma_origem,
        idioma_destino,
        manter_legenda,
        config: ConfiguracaoPipeline | None = None,
    ):
        """Loop principal de processamento em lote."""
        log = self._callbacks.get('log', print)
        ask_overwrite = self._callbacks.get('ask_overwrite', lambda x: False)
        ask_whisper = self._callbacks.get('ask_whisper', None)
        ask_output_format = self._callbacks.get('ask_output_format', None)
        ask_dependencies = self._callbacks.get('ask_dependencies', None)
        update_progress = self._callbacks.get('progress', lambda c, t: None)
        on_finish = self._callbacks.get('finish', lambda: None)

        try:
            dest_norm = Idiomas.normalizar_destino(idioma_destino) or Idiomas.para_google(idioma_destino)
            if not dest_norm or dest_norm == "auto":
                log(f"[ERRO CRÍTICO] Idioma de destino inválido ou não suportado: '{idioma_destino}'. Operação cancelada.")
                return
            idioma_destino = dest_norm

            tempo_total_inicio = time.time()
            with self._lock_execucao:
                self._fila_trabalho = list(files) if files else []
            fila_inicial = list(self._fila_trabalho)
            total_arquivos = len(fila_inicial)
            arquivos_sucesso = 0

            log("=" * 60)
            log(f"INICIANDO PROCESSAMENTO EM LOTE: {total_arquivos} arquivo(s)")
            log("=" * 60)

            if config is not None:
                provedor = config.provedor_traducao
                modelo = config.modelo_traducao
            else:
                provedor = str(PreferenciasUsuario.obter("provedor_traducao", "google") or "google")
                modelo = str(PreferenciasUsuario.obter("modelo_traducao", "") or "")

            engine_compartilhado = FabricaTradutores.criar(
                provedor=provedor,
                modelo=modelo,
                max_retries=GerenciadorConfig.MAX_RETENTATIVAS,
            )
            cache_compartilhado = CacheTraducoes()

            for index, origem in enumerate(fila_inicial, 1):
                if not self._is_running:
                    break
                with self._lock_execucao:
                    if origem not in self._fila_trabalho:
                        log(f"\n--- Arquivo [{index}/{total_arquivos}]: {os.path.basename(origem)} (removido da fila, pulando) ---")
                        continue

                self.arquivo_em_processamento = origem
                try:
                    inicio_arquivo = time.time()
                    log(f"\n--- Arquivo [{index}/{total_arquivos}]: {os.path.basename(origem)} ---")

                    processador = FabricaProcessadores.get_processor(
                        origem,
                        log,
                        update_progress,
                        ask_overwrite,
                        lambda: self._is_running,
                        engine=engine_compartilhado,
                        ask_whisper_cb=ask_whisper,
                        ask_output_format_cb=ask_output_format,
                        ask_dependencies_cb=ask_dependencies,
                        cache=cache_compartilhado,
                        config=config,
                    )
                    resultado = processador.process(origem, idioma_origem, idioma_destino, manter_legenda)

                    if resultado:
                        elapsed = int(time.time() - inicio_arquivo)
                        log(f"-> Sucesso! Tempo gasto: {elapsed}s.")
                        arquivos_sucesso += 1

                except ExcecaoAutenticacaoProvedor as e:
                    log(f"[ERRO CRÍTICO] Falha de autenticação/credencial em {os.path.basename(origem)}: {e}. Interrompendo fila.")
                    break
                except ExcecaoDisjuntorAberto as e:
                    log(f"[ERRO CRÍTICO] Disjuntor aberto durante {os.path.basename(origem)}: {e}. Interrompendo fila para evitar bloqueio.")
                    break
                except Exception as e:
                    msg_err = str(e).lower()
                    if "circuit breaker" in msg_err or "disjuntor" in msg_err:
                        log(f"[ERRO CRÍTICO] Disjuntor aberto durante {os.path.basename(origem)}: {e}. Interrompendo fila para evitar bloqueio.")
                        break
                    log(f"[ERRO CRÍTICO] Falha no arquivo {os.path.basename(origem)}: {e}")
                    continue

            tempo_total_gasto = int(time.time() - tempo_total_inicio)
            log("\n" + "=" * 60)
            log("PROCESSAMENTO EM LOTE FINALIZADO")
            log(f"Sucesso: {arquivos_sucesso} de {total_arquivos} arquivos.")
            log(f"Tempo Total Gasto: {tempo_total_gasto}s")
            log("=" * 60)
        finally:
            with self._lock_execucao:
                self.arquivo_em_processamento = None
                self._is_running = False
                self._fila_trabalho = []
            on_finish()
