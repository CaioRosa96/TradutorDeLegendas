"""Presenter puro (sem dependencias graficas) do seletor de temas visuais."""
from __future__ import annotations

from collections.abc import Iterable, Mapping
from dataclasses import dataclass
from typing import Any


@dataclass(frozen=True, slots=True)
class ItemTemaUi:
    """Descreve um cartao de tema renderizavel com chaves i18n e tokens de cor."""

    chave: str
    chave_nome_i18n: str
    chave_desc_i18n: str
    ativo: bool
    chave_botao_i18n: str
    token_fundo: str
    token_borda: str
    token_botao: str
    token_botao_hover: str
    peso_fonte: str

    def formatar_rotulo(self, nome_exibicao: str) -> str:
        """Prefixa o tema ativo com marcador textual sobrio (sem emojis)."""
        return f"{'* ' if self.ativo else '  '}{nome_exibicao}"


class TemaPresenter:
    """Calcula a lista ordenada de temas e o modo CTk sem importar Tkinter."""

    ORDEM_EXIBICAO: tuple[str, ...] = ("escuro", "claro", "alto_contraste", "ms_dos")
    MODO_CTK_PADRAO = "Dark"

    @classmethod
    def listar(cls, tema_ativo: str, temas_disponiveis: Iterable[str]) -> tuple[ItemTemaUi, ...]:
        """Retorna os temas na ordem canonica, seguidos de temas extras em ordem alfabetica."""
        disponiveis = list(dict.fromkeys(temas_disponiveis))
        ordenados = [c for c in cls.ORDEM_EXIBICAO if c in disponiveis]
        ordenados += sorted(c for c in disponiveis if c not in cls.ORDEM_EXIBICAO)
        return tuple(cls._criar_item(chave, chave == tema_ativo) for chave in ordenados)

    @staticmethod
    def _criar_item(chave: str, ativo: bool) -> ItemTemaUi:
        return ItemTemaUi(
            chave=chave,
            chave_nome_i18n=f"tema_{chave}_nome",
            chave_desc_i18n=f"tema_{chave}_desc",
            ativo=ativo,
            chave_botao_i18n="tema_btn_ativo" if ativo else "tema_btn_aplicar",
            token_fundo="bg_card_hover" if ativo else "bg_card",
            token_borda="destaque_azul" if ativo else "borda_card",
            token_botao="destaque_verde" if ativo else "destaque_azul",
            token_botao_hover="destaque_verde_hover" if ativo else "destaque_azul_hover",
            peso_fonte="bold" if ativo else "normal",
        )

    @classmethod
    def validar_chave(cls, chave: str, temas: Mapping[str, Any]) -> bool:
        """Confirma se a chave corresponde a um tema registrado."""
        return bool(chave) and chave in temas

    @classmethod
    def resolver_modo_ctk(cls, chave: str, temas: Mapping[str, Mapping[str, Any]]) -> str:
        """Retorna o modo de aparencia CTk do tema, com fallback seguro para 'Dark'."""
        config = temas.get(chave) or {}
        modo = str(config.get("ctk_mode") or cls.MODO_CTK_PADRAO)
        return modo if modo in ("Dark", "Light", "System") else cls.MODO_CTK_PADRAO
