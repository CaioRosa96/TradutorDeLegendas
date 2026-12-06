"""Presenter puro (sem dependencias graficas) do modal de dependencias MKVToolNix."""
from __future__ import annotations

from collections.abc import Callable
from dataclasses import dataclass

ValidadorPasta = Callable[[str], tuple[bool, str]]


@dataclass(frozen=True, slots=True)
class EstadoUiDependencias:
    """Estado visual deterministico calculado para o modal de dependencias."""

    chave_status: str
    args_status: tuple[object, ...]
    token_cor: str
    botoes_habilitados: bool
    exibir_progresso: bool
    progresso_indeterminado: bool = False
    fracao_progresso: float = 0.0


class DependenciasPresenter:
    """Maquina de estados do fluxo de download/selecao do MKVToolNix sem Tkinter."""

    BYTES_POR_MB = 1024 * 1024

    def __init__(self) -> None:
        self._baixando = False
        self._cancelado = False
        self._decidido = False

    @property
    def baixando(self) -> bool:
        return self._baixando

    @property
    def cancelado(self) -> bool:
        return self._cancelado

    @property
    def decidido(self) -> bool:
        return self._decidido

    @classmethod
    def calcular_progresso(cls, baixados: int, total: int) -> tuple[float, int, float, float]:
        """Retorna (fracao, porcentagem, MB baixados, MB totais) com limites seguros."""
        baixados_seguro = max(0, int(baixados))
        total_seguro = max(1, int(total))
        fracao = min(1.0, baixados_seguro / total_seguro)
        return (
            fracao,
            int(fracao * 100),
            baixados_seguro / cls.BYTES_POR_MB,
            max(0, int(total)) / cls.BYTES_POR_MB,
        )

    def iniciar_download(self) -> EstadoUiDependencias | None:
        """Transita para o estado de download; retorna None se ja houver download ativo."""
        if self._baixando or self._decidido:
            return None
        self._baixando = True
        self._cancelado = False
        return EstadoUiDependencias(
            chave_status="lbl_dep_instalando_winget",
            args_status=(),
            token_cor="destaque_azul",
            botoes_habilitados=False,
            exibir_progresso=True,
            progresso_indeterminado=True,
        )

    def progresso(self, baixados: int, total: int) -> EstadoUiDependencias:
        """Calcula o estado de progresso determinado do download."""
        fracao, pct, mb_b, mb_t = self.calcular_progresso(baixados, total)
        return EstadoUiDependencias(
            chave_status="lbl_dep_baixando",
            args_status=(pct, mb_b, mb_t),
            token_cor="destaque_azul",
            botoes_habilitados=False,
            exibir_progresso=True,
            fracao_progresso=fracao,
        )

    def concluir_download(self, sucesso: bool, caminho: str) -> EstadoUiDependencias:
        """Finaliza o download indicando sucesso (com caminho) ou erro recuperavel."""
        self._baixando = False
        if sucesso:
            return self._estado_sucesso(caminho)
        return EstadoUiDependencias(
            chave_status="lbl_dep_erro_download",
            args_status=(),
            token_cor="destaque_vermelho",
            botoes_habilitados=True,
            exibir_progresso=False,
        )

    def selecionar_pasta(self, pasta: str, validador: ValidadorPasta) -> EstadoUiDependencias | None:
        """Valida a pasta escolhida; retorna None quando a acao deve ser ignorada."""
        if self._baixando or self._decidido or not (pasta or "").strip():
            return None
        sucesso, caminho_validado = validador(pasta)
        if sucesso:
            return self._estado_sucesso(caminho_validado)
        return EstadoUiDependencias(
            chave_status="lbl_dep_pasta_invalida",
            args_status=(),
            token_cor="destaque_vermelho",
            botoes_habilitados=True,
            exibir_progresso=False,
        )

    def cancelar(self) -> None:
        """Sinaliza cancelamento cooperativo para o worker de download."""
        self._cancelado = True

    def finalizar(self) -> bool:
        """Marca a decisao como tomada; retorna False se ja havia sido finalizado (idempotente)."""
        if self._decidido:
            return False
        self._decidido = True
        return True

    @staticmethod
    def _estado_sucesso(caminho: str) -> EstadoUiDependencias:
        return EstadoUiDependencias(
            chave_status="lbl_dep_sucesso",
            args_status=(caminho,),
            token_cor="destaque_verde",
            botoes_habilitados=False,
            exibir_progresso=False,
        )
