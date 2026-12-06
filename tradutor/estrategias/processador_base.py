import asyncio
import os
import shutil
from abc import ABC, abstractmethod

from ..config import GerenciadorConfig
from ..contratos import ConfiguracaoPipeline
from ..idiomas import Idiomas
from ..servico_traducao import ServicoTraducao
from ..tradutores import FabricaTradutores


class ProcessadorArquivoBase(ABC):
    """
    Template Method Pattern: Define o esqueleto do processamento
    de qualquer arquivo (MKV, SRT, ASS, TXT). Delega os detalhes
    específicos para as subclasses (Estratégias).
    """

    def __init__(
        self,
        log_cb,
        progress_cb,
        ask_overwrite_cb,
        is_running_cb,
        engine=None,
        ask_whisper_cb=None,
        ask_output_format_cb=None,
        ask_dependencies_cb=None,
        output_dir=None,
        cache=None,
        config: ConfiguracaoPipeline | None = None,
    ):
        self.log = log_cb
        self.update_progress = progress_cb
        self.ask_overwrite = ask_overwrite_cb
        self.is_running = is_running_cb
        self.engine = engine
        self.ask_whisper = ask_whisper_cb
        self.ask_output_format = ask_output_format_cb
        self.ask_dependencies = ask_dependencies_cb
        self.output_dir = output_dir
        self.cache = cache
        self.config = config
        self.ultimos_caminhos_saida: dict[str, str | None] = {}
        self.ultimo_idioma_detectado: str | None = None

    def _resolver_motor_traducao(self):
        """Retorna o motor injetado ou cria o provedor configurado na fábrica."""
        if self.engine is not None:
            return self.engine
        provedor = self.config.provedor_traducao if self.config is not None else "google"
        modelo = self.config.modelo_traducao if self.config is not None else ""
        return FabricaTradutores.criar(
            provedor=provedor,
            modelo=modelo,
            max_retries=GerenciadorConfig.MAX_RETENTATIVAS,
        )

    def _executar_etapa_traducao(
        self,
        origem: str,
        arq_trabalho: str,
        caminho_legenda_final: str,
        idioma_real: str,
        idioma_destino: str,
        mesmo_idioma: bool,
    ) -> bool:
        """Executa a cópia direta ou a tradução assíncrona para a legenda de saída."""
        if mesmo_idioma and self.deve_copiar_sem_traduzir():
            shutil.copyfile(arq_trabalho, caminho_legenda_final)
            return True

        self.log(self.get_translation_message())
        translator_svc = ServicoTraducao(
            logger=self.log,
            progress_callback=self.update_progress,
            is_cancelled_callback=lambda: not self.is_running(),
            engine=self._resolver_motor_traducao(),
            video_filename=os.path.basename(origem),
            cache=self.cache,
        )
        sucesso_trad = asyncio.run(
            translator_svc.pipeline(arq_trabalho, caminho_legenda_final, idioma_real, idioma_destino)
        )
        return bool(sucesso_trad and os.path.isfile(caminho_legenda_final))

    def process(self, origem, idioma_origem, idioma_destino, manter_legenda) -> bool:
        """Executa o pipeline padrão para um arquivo."""
        dest_norm = Idiomas.normalizar_destino(idioma_destino) or Idiomas.para_google(idioma_destino)
        if not dest_norm or dest_norm == "auto":
            self.log(f"[ERRO CRÍTICO] Idioma de destino inválido ou não suportado: '{idioma_destino}'.")
            return False
        idioma_destino = dest_norm

        arq_trabalho, idioma_real = self.prepare(origem, idioma_origem)
        if not arq_trabalho:
            return False
        self.ultimo_idioma_detectado = idioma_real

        src_google = Idiomas.para_google(idioma_real)
        if src_google == "auto":
            self.log("[AVISO] Idioma de origem indefinido no contêiner. Usando autodetecção.")
        else:
            self.log(f"Idioma de origem: {idioma_real} (Google: {src_google})")

        mesmo_idioma = src_google == idioma_destino.lower()
        if mesmo_idioma and not self._tratar_mesmo_idioma(src_google, arq_trabalho):
            return False

        caminhos_saida = self.get_output_paths(origem, idioma_destino, arq_trabalho)
        self.ultimos_caminhos_saida = dict(caminhos_saida)
        if not self._check_conflicts(caminhos_saida, arq_trabalho):
            return False

        caminho_legenda_final = caminhos_saida['legenda']
        legenda_preexistente = bool(caminho_legenda_final and os.path.isfile(caminho_legenda_final))
        legenda_gerada_nesta_execucao = False

        try:
            legenda_gerada_nesta_execucao = self._executar_etapa_traducao(
                origem, arq_trabalho, caminho_legenda_final, idioma_real, idioma_destino, mesmo_idioma
            )
            if not legenda_gerada_nesta_execucao:
                self.log("[ERRO CRÍTICO] Tradução falhou ou arquivo final ausente. Abortando multiplexação.")
                self.cleanup_temporary(arq_trabalho)
                self._limpar_legenda_intermediaria(
                    caminho_legenda_final, origem, manter_legenda, legenda_preexistente, legenda_gerada_nesta_execucao
                )
                return False

            if not self.is_running():
                self.cleanup_temporary(arq_trabalho)
                self._limpar_legenda_intermediaria(
                    caminho_legenda_final, origem, manter_legenda, legenda_preexistente, legenda_gerada_nesta_execucao
                )
                return False

            self.finalize(origem, caminho_legenda_final, caminhos_saida, idioma_destino, arq_trabalho, manter_legenda)
            return True

        except Exception as e:
            self.cleanup_temporary(arq_trabalho)
            self._limpar_legenda_intermediaria(
                caminho_legenda_final, origem, manter_legenda, legenda_preexistente, legenda_gerada_nesta_execucao
            )
            raise e

    def _tratar_mesmo_idioma(self, src_google: str, arq_trabalho: str) -> bool:
        """Trata arquivos cujo idioma de origem coincide com o destino."""
        if self.should_skip_if_same_language():
            self.log(f"-> Origem e destino iguais ({src_google}). Arquivo pulado.")
            self.cleanup_temporary(arq_trabalho)
            return False
        if self.deve_copiar_sem_traduzir():
            self.log(f"[INFO] Origem e destino iguais ({src_google}). Embutindo legenda transcrita diretamente.")
        else:
            self.log(
                f"[INFO] Origem declarada igual ao destino ({src_google}). Prosseguindo com tradução da legenda avulsa."
            )
        return True

    @staticmethod
    def _limpar_legenda_intermediaria(
        caminho_legenda_final: str | None,
        origem: str,
        manter_legenda: bool,
        legenda_preexistente: bool,
        legenda_gerada_nesta_execucao: bool,
    ) -> None:
        """Remove a legenda intermediária apenas se não era um arquivo preexistente intocado."""
        if (
            not manter_legenda
            and caminho_legenda_final
            and os.path.isfile(caminho_legenda_final)
            and os.path.abspath(caminho_legenda_final) != os.path.abspath(origem)
            and (legenda_gerada_nesta_execucao or not legenda_preexistente)
        ):
            try:
                os.remove(caminho_legenda_final)
            except OSError:
                pass

    def _check_conflicts(self, caminhos_saida: dict, arq_trabalho: str) -> bool:
        """Verifica se os arquivos de saída já existem e respeita a política configurada."""
        conflitos = [
            os.path.basename(p)
            for p in caminhos_saida.values()
            if p and os.path.exists(p)
        ]

        if conflitos:
            nomes = ", ".join(conflitos)
            if self.config is not None:
                if self.config.politica_sobrescrita == "sobrescrever":
                    self.log(f"-> Sobrescrita automática conforme política configurada ({nomes}).")
                    return True
                if self.config.politica_sobrescrita == "pular":
                    self.log(f"-> Arquivo pulado conforme política de sobrescrita ({nomes}).")
                    self.cleanup_temporary(arq_trabalho)
                    return False

            self.log(f"Aguardando confirmação para sobrescrever: {nomes}...")
            if not self.ask_overwrite(nomes):
                self.log("-> Arquivo pulado pelo usuário (não sobrescrever).")
                self.cleanup_temporary(arq_trabalho)
                return False
            self.log("-> Sobrescrita confirmada. Continuando...")
        return True

    @abstractmethod
    def prepare(self, origem: str, idioma_origem: str) -> tuple[str, str]:
        """Prepara o arquivo de legenda de trabalho e descobre o idioma real."""
        pass

    def deve_copiar_sem_traduzir(self) -> bool:
        """Indica se o arquivo preparado já está pronto no idioma de destino (ex: transcrição IA)."""
        return bool(getattr(self, "_transcrito_por_ia", False))

    @abstractmethod
    def should_skip_if_same_language(self) -> bool:
        """Define se deve abortar caso origem == destino."""
        pass

    @abstractmethod
    def cleanup_temporary(self, arq_trabalho: str):
        """Limpa arquivos temporários gerados na etapa prepare (se houver)."""
        pass

    @abstractmethod
    def get_output_paths(self, origem: str, idioma_destino: str, arq_trabalho: str) -> dict:
        """Retorna dicionário com caminhos de saída esperados ('legenda' e opcional 'video')."""
        pass

    @abstractmethod
    def get_translation_message(self) -> str:
        """Mensagem de log exibida antes de iniciar a tradução."""
        pass

    @abstractmethod
    def finalize(self, origem: str, legenda_traduzida: str, caminhos_saida: dict, idioma_destino: str, arq_trabalho: str, manter_legenda: bool):
        """Etapa pós-tradução (ex: muxing de vídeo e limpeza de temporários)."""
        pass
