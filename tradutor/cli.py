"""Interface de linha de comando (Headless CLI) para o TradutorLegendas26."""
from __future__ import annotations

import argparse
import json
import os
import sys
import time
from collections.abc import Callable, Sequence
from dataclasses import asdict, dataclass
from enum import IntEnum

from .config import GerenciadorConfig
from .contratos import ConfiguracaoPipeline
from .diagnostico_sistema import executar_diagnostico_sistema, formatar_relatorio_diagnostico
from .estrategias.fabrica import FabricaProcessadores
from .idiomas import Idiomas
from .logger import app_logger
from .manipulador_mkv import ManipuladorMkv
from .tradutores.base import ExcecaoAutenticacaoProvedor, ExcecaoDisjuntorAberto


class CodigoSaidaCli(IntEnum):
    """Codigos de saida padronizados da CLI."""

    SUCESSO = 0
    ERRO_FATAL_ARQUIVO = 1
    IGNORADO_IDIOMA_EXISTENTE = 2
    ERRO_REDE_OU_DISJUNTOR = 3
    SEM_LEGENDA_DISPONIVEL = 4
    DEPENDENCIA_AUSENTE = 5
    ERRO_AUTENTICACAO = 6


@dataclass(frozen=True, slots=True)
class ResultadoExecucaoCli:
    """Metadados do resultado emitidos estruturadamente no stdout."""

    status: str
    exit_code: int
    input_path: str
    output_video_path: str | None
    output_subtitle_path: str | None
    source_lang_detected: str | None
    target_lang: str
    anime_title_used: str | None
    glossary_terms_count: int
    used_whisper_transcription: bool
    elapsed_seconds: float
    error_message: str | None = None


def construir_parser() -> argparse.ArgumentParser:
    """Cria o parser de argumentos de linha de comando."""
    parser = argparse.ArgumentParser(
        prog="TradutorLegendas26",
        description="Interface de Linha de Comando Headless do Tradutor de Legendas.",
    )
    parser.add_argument("--headless", action="store_true", help="Executa sem interface grafica.")
    parser.add_argument(
        "--check",
        action="store_true",
        help="Valida MKVToolNix, FFmpeg, GPU/VRAM, cache SQLite e permissoes sem exigir --input.",
    )
    parser.add_argument("-i", "--input", required=False, default=None, help="Caminho do arquivo de video ou legenda.")
    parser.add_argument("-o", "--output-dir", default=None, help="Diretorio de saida customizado.")
    parser.add_argument("-s", "--src", default="auto", help="Idioma de origem (padrao: auto).")
    parser.add_argument("-d", "--dest", default="pt", help="Idioma de destino (padrao: pt).")
    parser.add_argument("--anime-title", default=None, help="Titulo canonico do anime para o glossario.")
    parser.add_argument("--anilist-id", type=int, default=None, help="ID do anime no AniList.")
    parser.add_argument(
        "--skip-if-target-exists",
        action="store_true",
        help="Retorna codigo 2 se o video ja possuir legenda no idioma de destino.",
    )
    parser.add_argument("--keep-external-sub", action="store_true", help="Mantem arquivo de legenda externo.")
    parser.add_argument("--enable-whisper", action="store_true", help="Ativa transcricao Whisperfile se sem legenda.")
    parser.add_argument("--force-whisper", action="store_true", help="Forca transcricao via Whisperfile ignorando legendas embutidas.")
    parser.add_argument(
        "--whisper-device",
        choices=["auto", "gpu", "cpu"],
        default="auto",
        help="Modo de aceleracao do Whisper (padrao: auto).",
    )
    parser.add_argument(
        "--download-gpu-runtime",
        action="store_true",
        help="Autoriza download verificado do runtime GPU Vulkan se o hardware for compativel.",
    )
    parser.add_argument(
        "--provider",
        choices=["google", "deepl", "gemini", "openai_compat"],
        default="google",
        help="Provedor de traducao (padrao: google).",
    )
    parser.add_argument("--model", default="", help="Modelo especifico do provedor (quando aplicavel).")
    parser.add_argument("-y", "--overwrite", action="store_true", help="Sobrescreve arquivos de saida sem perguntar.")
    parser.add_argument(
        "--json-output",
        "--json",
        dest="json_output",
        action="store_true",
        help="Imprime JSON de resultado no stdout.",
    )
    return parser


def _criar_resultado(
    status: str,
    exit_code: int,
    input_path: str,
    target_lang: str,
    anime_title: str | None,
    inicio_tempo: float,
    *,
    output_video_path: str | None = None,
    output_subtitle_path: str | None = None,
    source_lang_detected: str | None = None,
    glossary_terms_count: int = 0,
    used_whisper_transcription: bool = False,
    error_message: str | None = None,
) -> ResultadoExecucaoCli:
    """Instancia ResultadoExecucaoCli calculando automaticamente a duracao decorrida."""
    return ResultadoExecucaoCli(
        status=status,
        exit_code=exit_code,
        input_path=input_path,
        output_video_path=output_video_path,
        output_subtitle_path=output_subtitle_path,
        source_lang_detected=source_lang_detected,
        target_lang=target_lang,
        anime_title_used=anime_title,
        glossary_terms_count=glossary_terms_count,
        used_whisper_transcription=used_whisper_transcription,
        elapsed_seconds=round(time.time() - inicio_tempo, 2),
        error_message=error_message,
    )


def _validar_entrada(
    args: argparse.Namespace,
    input_path: str,
    inicio_tempo: float,
) -> tuple[str, str, bool] | ResultadoExecucaoCli:
    """Valida idioma de destino, existencia do arquivo e identifica se e video."""
    dest_norm = Idiomas.normalizar_destino(args.dest)
    if not dest_norm:
        suportados = ", ".join(Idiomas.DESTINOS_SUPORTADOS)
        return _criar_resultado(
            "ERRO_FATAL_ARQUIVO",
            CodigoSaidaCli.ERRO_FATAL_ARQUIVO,
            input_path,
            args.dest,
            args.anime_title,
            inicio_tempo,
            error_message=f"Idioma de destino invalido: '{args.dest}'. Destinos suportados: {suportados}",
        )

    src_norm = Idiomas.para_google(args.src)
    if not os.path.isfile(input_path):
        return _criar_resultado(
            "ERRO_FATAL_ARQUIVO",
            CodigoSaidaCli.ERRO_FATAL_ARQUIVO,
            input_path,
            dest_norm,
            args.anime_title,
            inicio_tempo,
            source_lang_detected=src_norm,
            error_message=f"Arquivo de entrada inexistente: {input_path}",
        )

    ext = os.path.splitext(input_path)[1].lower()
    is_video = ext in FabricaProcessadores.EXTENSOES_VIDEO
    return src_norm, dest_norm, is_video


def _validar_precondicoes_video(
    input_path: str,
    src_norm: str,
    dest_norm: str,
    args: argparse.Namespace,
    inicio_tempo: float,
) -> ResultadoExecucaoCli | None:
    """Verifica dependencias externas e trilhas disponiveis antes de processar videos."""
    if not GerenciadorConfig.check_dependencies():
        return _criar_resultado(
            "DEPENDENCIA_AUSENTE",
            CodigoSaidaCli.DEPENDENCIA_AUSENTE,
            input_path,
            dest_norm,
            args.anime_title,
            inicio_tempo,
            source_lang_detected=src_norm,
            error_message="MKVToolNix nao encontrado ou dependencias ausentes.",
        )

    if args.skip_if_target_exists:
        try:
            for lang in ManipuladorMkv.listar_idiomas_legendas([input_path]):
                if Idiomas.para_google(lang) == dest_norm:
                    return _criar_resultado(
                        "IGNORADO_IDIOMA_EXISTENTE",
                        CodigoSaidaCli.IGNORADO_IDIOMA_EXISTENTE,
                        input_path,
                        dest_norm,
                        args.anime_title,
                        inicio_tempo,
                        output_video_path=input_path,
                        source_lang_detected=lang,
                    )
        except Exception as e:
            app_logger.warning(f"Falha ao checar trilhas existentes: {e}")

    try:
        sem_legenda = ManipuladorMkv.identificar_mkvs_sem_legenda([input_path])
        if input_path in sem_legenda and not args.enable_whisper:
            return _criar_resultado(
                "SEM_LEGENDA_DISPONIVEL",
                CodigoSaidaCli.SEM_LEGENDA_DISPONIVEL,
                input_path,
                dest_norm,
                args.anime_title,
                inicio_tempo,
                source_lang_detected=src_norm,
                error_message="O video nao possui legendas embutidas e Whisper esta desativado.",
            )
    except Exception as e:
        app_logger.warning(f"Falha ao inspecionar presenca de legendas: {e}")

    return None


def _enriquecer_glossario_cli(input_path: str, args: argparse.Namespace, log: Callable[[str], None]) -> int:
    """Executa pre-alimentacao opcional do glossario via AniList e retorna total de termos."""
    if not (args.anime_title or args.anilist_id is not None):
        return 0

    try:
        from .anilist import auto_alimentar
        caminho_gloss = auto_alimentar(
            input_path,
            anime_title=args.anime_title,
            anilist_id=args.anilist_id,
        )
        if caminho_gloss and os.path.isfile(caminho_gloss):
            with open(caminho_gloss, encoding="utf-8") as f:
                return sum(1 for line in f if line.strip() and not line.strip().startswith("#"))
    except Exception as e:
        log(f"[AVISO] Falha ao auto-alimentar glossario: {e}")
    return 0


def _executar_pipeline_cli(
    input_path: str,
    is_video: bool,
    src_norm: str,
    dest_norm: str,
    args: argparse.Namespace,
    glossary_count: int,
    inicio_tempo: float,
    log: Callable[[str], None],
) -> ResultadoExecucaoCli:
    """Instancia ConfiguracaoPipeline e executa a estrategia correspondente sem mutar preferencias."""
    config_cli = ConfiguracaoPipeline(
        idioma_destino=dest_norm,
        idioma_origem=src_norm,
        politica_sobrescrita="sobrescrever" if args.overwrite else "pular",
        formato_saida_video="converter_mkv",
        manter_legenda_externa=bool(args.keep_external_sub),
        habilitar_whisper=bool(args.enable_whisper),
        forcar_whisper=bool(getattr(args, "force_whisper", False)),
        provedor_traducao=str(getattr(args, "provider", "google") or "google"),
        modelo_traducao=str(getattr(args, "model", "") or ""),
        aceleracao_whisper=str(getattr(args, "whisper_device", "auto") or "auto"),
        baixar_runtime_gpu=bool(getattr(args, "download_gpu_runtime", False)),
    )

    try:
        processador = FabricaProcessadores.get_processor(
            input_path,
            log_cb=log,
            progress_cb=lambda c, t: None,
            ask_overwrite_cb=lambda _: bool(args.overwrite),
            is_running_cb=lambda: True,
            ask_whisper_cb=lambda _: bool(args.enable_whisper),
            ask_output_format_cb=lambda *_: "converter_mkv",
            output_dir=args.output_dir,
            config=config_cli,
        )

        sucesso = processador.process(
            input_path,
            idioma_origem=src_norm,
            idioma_destino=dest_norm,
            manter_legenda=args.keep_external_sub,
        )

        raw_detected = getattr(processador, "ultimo_idioma_detectado", None)
        detected_src = raw_detected if isinstance(raw_detected, str) and raw_detected else src_norm

        if sucesso:
            ultimos = getattr(processador, "ultimos_caminhos_saida", None)
            caminhos = ultimos if isinstance(ultimos, dict) and ultimos else processador.get_output_paths(
                input_path, dest_norm, input_path
            )
            out_video = caminhos.get("video")
            out_sub = caminhos.get("legenda") if (args.keep_external_sub or not is_video) else None
            used_whisper = bool(getattr(processador, "_transcrito_por_ia", False))
            return _criar_resultado(
                "SUCESSO",
                CodigoSaidaCli.SUCESSO,
                input_path,
                dest_norm,
                args.anime_title,
                inicio_tempo,
                output_video_path=out_video,
                output_subtitle_path=out_sub,
                source_lang_detected=detected_src,
                glossary_terms_count=glossary_count,
                used_whisper_transcription=used_whisper,
            )

        return _criar_resultado(
            "ERRO_FATAL_ARQUIVO",
            CodigoSaidaCli.ERRO_FATAL_ARQUIVO,
            input_path,
            dest_norm,
            args.anime_title,
            inicio_tempo,
            source_lang_detected=detected_src,
            glossary_terms_count=glossary_count,
            error_message="Processamento nao concluido.",
        )

    except ExcecaoAutenticacaoProvedor as e:
        return _criar_resultado(
            "ERRO_AUTENTICACAO",
            CodigoSaidaCli.ERRO_AUTENTICACAO,
            input_path,
            dest_norm,
            args.anime_title,
            inicio_tempo,
            source_lang_detected=src_norm,
            glossary_terms_count=glossary_count,
            error_message=f"Falha de autenticacao no provedor: {e}",
        )
    except ExcecaoDisjuntorAberto as e:
        return _criar_resultado(
            "ERRO_REDE_OU_DISJUNTOR",
            CodigoSaidaCli.ERRO_REDE_OU_DISJUNTOR,
            input_path,
            dest_norm,
            args.anime_title,
            inicio_tempo,
            source_lang_detected=src_norm,
            glossary_terms_count=glossary_count,
            error_message=f"Circuit Breaker aberto: {e}",
        )
    except Exception as e:
        msg = str(e).lower()
        eh_rede = any(termo in msg for termo in ("circuit breaker", "disjuntor", "rate limit", "conexao"))
        cod = CodigoSaidaCli.ERRO_REDE_OU_DISJUNTOR if eh_rede else CodigoSaidaCli.ERRO_FATAL_ARQUIVO
        status_str = "ERRO_REDE_OU_DISJUNTOR" if eh_rede else "ERRO_FATAL_ARQUIVO"
        return _criar_resultado(
            status_str,
            cod,
            input_path,
            dest_norm,
            args.anime_title,
            inicio_tempo,
            source_lang_detected=src_norm,
            glossary_terms_count=glossary_count,
            error_message=str(e),
        )


def _criar_logger_cli(json_output: bool):
    """Cria função de logging segura para stdout/stderr no modo CLI."""
    def log(msg: str) -> None:
        app_logger.info(msg)
        if json_output:
            if sys.stderr is not None:
                sys.stderr.write(str(msg) + "\n")
                sys.stderr.flush()
        elif sys.stdout is not None:
            print(msg)
    return log


def _emitir_resposta_cli(resultado: ResultadoExecucaoCli, json_output: bool, log) -> int:
    """Emite o resultado final da execução CLI em JSON ou texto legível."""
    if json_output:
        if sys.stdout is not None:
            sys.stdout.write(json.dumps(asdict(resultado), ensure_ascii=False) + "\n")
            sys.stdout.flush()
        return resultado.exit_code

    log(f"Status: {resultado.status} (Exit Code: {resultado.exit_code})")
    if resultado.error_message:
        log(f"Erro: {resultado.error_message}")
    if resultado.output_video_path:
        log(f"Video final: {resultado.output_video_path}")
    if resultado.output_subtitle_path:
        log(f"Legenda final: {resultado.output_subtitle_path}")
    return resultado.exit_code


def _executar_modo_check(json_output: bool, log: Callable[[str], None]) -> int:
    """Executa o autodiagnostico --check e emite JSON ou relatorio legivel."""
    diag = executar_diagnostico_sistema()
    if json_output:
        if sys.stdout is not None:
            sys.stdout.write(json.dumps(diag.para_dict(), ensure_ascii=False) + "\n")
            sys.stdout.flush()
        return diag.exit_code
    log(formatar_relatorio_diagnostico(diag))
    return diag.exit_code


def executar_cli(args_list: Sequence[str] | None = None) -> int:
    """Ponto de entrada da execucao em modo headless."""
    parser = construir_parser()
    args = parser.parse_args(args_list)
    json_output = bool(args.json_output)
    log = _criar_logger_cli(json_output)

    if getattr(args, "check", False):
        return _executar_modo_check(json_output, log)

    inicio_tempo = time.time()
    if not args.input:
        faltando = _criar_resultado(
            "ERRO_FATAL_ARQUIVO",
            CodigoSaidaCli.ERRO_FATAL_ARQUIVO,
            "",
            str(args.dest or "pt"),
            args.anime_title,
            inicio_tempo,
            error_message="O argumento -i/--input e obrigatorio quando --check nao for informado.",
        )
        return _emitir_resposta_cli(faltando, json_output, log)

    if getattr(args, "force_whisper", False):
        args.enable_whisper = True

    input_path = os.path.abspath(args.input)

    validacao = _validar_entrada(args, input_path, inicio_tempo)
    if isinstance(validacao, ResultadoExecucaoCli):
        return _emitir_resposta_cli(validacao, json_output, log)

    src_norm, dest_norm, is_video = validacao
    if is_video:
        precond = _validar_precondicoes_video(input_path, src_norm, dest_norm, args, inicio_tempo)
        if precond is not None:
            return _emitir_resposta_cli(precond, json_output, log)

    glossary_count = _enriquecer_glossario_cli(input_path, args, log)
    resultado = _executar_pipeline_cli(
        input_path, is_video, src_norm, dest_norm, args, glossary_count, inicio_tempo, log
    )
    return _emitir_resposta_cli(resultado, json_output, log)
