"""Diagnostico estruturado de dependencias, GPU/VRAM, cache SQLite e permissoes de escrita."""
from __future__ import annotations

import os
from dataclasses import asdict, dataclass
from typing import Any

from .cache import SCHEMA_VERSION, CacheTraducoes
from .config import GerenciadorConfig
from .logger import escolher_diretorio_logs
from .transcritores.hardware_gpu import DetectorHardwareGPU, InfoGPU
from .versao import InfoVersao


def verificar_permissao_escrita(diretorio: str) -> bool:
    """Testa criacao e remocao de arquivo sonda para confirmar permissao real de escrita."""
    if not diretorio:
        return False
    try:
        os.makedirs(diretorio, exist_ok=True)
        sonda = os.path.join(diretorio, f".sonda_escrita_{os.getpid()}.tmp")
        with open(sonda, "w", encoding="utf-8") as arq:
            arq.write("ok")
        os.remove(sonda)
        return True
    except OSError:
        return False


def _diagnosticar_cache_sqlite() -> dict[str, Any]:
    """Inicializa o cache SQLite WAL e verifica a integridade de PRAGMA user_version."""
    try:
        cache = CacheTraducoes()
        versao_schema = cache.obter_versao_schema()
        ok = versao_schema == SCHEMA_VERSION
        erro = None if ok else f"Versao de schema inesperada: {versao_schema} (esperado {SCHEMA_VERSION})"
        return {
            "caminho": cache.db_path,
            "ok": ok,
            "schema_version": versao_schema,
            "erro": erro,
        }
    except Exception as exc:
        return {
            "caminho": os.environ.get("TRADUTOR_CACHE_DB") or "cache_traducoes.db",
            "ok": False,
            "schema_version": 0,
            "erro": str(exc),
        }


@dataclass(frozen=True, slots=True)
class ResultadoDiagnosticoCli:
    """Relatorio estruturado do modo --check da CLI."""

    status: str
    exit_code: int
    versao_app: str
    mkvtoolnix_disponivel: bool
    mkvtoolnix_caminho: str | None
    ffmpeg_disponivel: bool
    ffmpeg_caminho: str | None
    gpu: dict[str, Any]
    permissoes: dict[str, Any]
    cache_sqlite: dict[str, Any]
    error_message: str | None = None

    def para_dict(self) -> dict[str, Any]:
        return asdict(self)


def executar_diagnostico_sistema() -> ResultadoDiagnosticoCli:
    """Inspeciona MKVToolNix, FFmpeg, GPU/VRAM, cache SQLite e permissoes locais sem exigir --input."""
    mkv_ok = bool(GerenciadorConfig.check_dependencies())
    mkv_caminho = GerenciadorConfig.get_mkvtoolnix_path() if mkv_ok else None

    ffmpeg_caminho = GerenciadorConfig.get_ffmpeg_path()
    ffmpeg_ok = bool(ffmpeg_caminho)

    info_gpu: InfoGPU = DetectorHardwareGPU.detectar()
    dados_gpu = asdict(info_gpu)

    dir_exec = os.path.abspath(GerenciadorConfig.DIRETORIO_EXECUCAO)
    dir_logs = os.path.abspath(escolher_diretorio_logs())
    escrita_exec = verificar_permissao_escrita(dir_exec)
    escrita_logs = verificar_permissao_escrita(dir_logs)
    permissoes = {
        "diretorio_execucao": dir_exec,
        "escrita_execucao": escrita_exec,
        "diretorio_logs": dir_logs,
        "escrita_logs": escrita_logs,
    }

    cache_info = _diagnosticar_cache_sqlite()
    falhas: list[str] = []
    if not escrita_exec:
        falhas.append(f"Sem permissao de escrita no diretorio de execucao: {dir_exec}")
    if not escrita_logs:
        falhas.append(f"Sem permissao de escrita no diretorio de logs: {dir_logs}")
    if not cache_info["ok"]:
        falhas.append(f"Falha no cache SQLite: {cache_info['erro']}")

    sucesso = not falhas
    return ResultadoDiagnosticoCli(
        status="SUCESSO" if sucesso else "ERRO_FATAL_ARQUIVO",
        exit_code=0 if sucesso else 1,
        versao_app=InfoVersao.NUMERO,
        mkvtoolnix_disponivel=mkv_ok,
        mkvtoolnix_caminho=mkv_caminho,
        ffmpeg_disponivel=ffmpeg_ok,
        ffmpeg_caminho=ffmpeg_caminho,
        gpu=dados_gpu,
        permissoes=permissoes,
        cache_sqlite=cache_info,
        error_message="; ".join(falhas) if falhas else None,
    )


def formatar_relatorio_diagnostico(diag: ResultadoDiagnosticoCli) -> str:
    """Formata o diagnostico em texto sobrio para inspecao humana no terminal."""
    status_cab = "OK" if diag.exit_code == 0 else "FALHA"
    gpu = diag.gpu
    resumo_gpu = (
        f"{gpu['nome']} ({gpu['vram_livre_mb']}/{gpu['vram_total_mb']} MB VRAM, Vulkan={gpu['suporta_vulkan']})"
        if gpu.get("disponivel")
        else "AUSENTE (fallback CPU)"
    )
    linhas = [
        f"TradutorLegendas26 Diagnostics [{status_cab}] - v{diag.versao_app}",
        f"  MKVToolNix : {'DISPONIVEL' if diag.mkvtoolnix_disponivel else 'AUSENTE'}"
        + (f" ({diag.mkvtoolnix_caminho})" if diag.mkvtoolnix_caminho else ""),
        f"  FFmpeg     : {'DISPONIVEL' if diag.ffmpeg_disponivel else 'AUSENTE'}"
        + (f" ({diag.ffmpeg_caminho})" if diag.ffmpeg_caminho else ""),
        f"  GPU / VRAM : {resumo_gpu}",
        f"  Permissoes : execucao={'OK' if diag.permissoes['escrita_execucao'] else 'NEGADA'}, "
        f"logs={'OK' if diag.permissoes['escrita_logs'] else 'NEGADA'}",
        f"  SQLite WAL : {'OK' if diag.cache_sqlite['ok'] else 'FALHA'} "
        f"(schema v{diag.cache_sqlite['schema_version']}, {diag.cache_sqlite['caminho']})",
    ]
    if diag.error_message:
        linhas.append(f"  Erro       : {diag.error_message}")
    return "\n".join(linhas)
