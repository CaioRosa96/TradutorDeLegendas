"""Presenter puro (sem dependencias graficas) do Grimorio de Glossarios."""
from __future__ import annotations

import os
from collections.abc import Iterable, Mapping
from typing import Any

DadosGlossario = dict[str, Any]


class GrimorioPresenter:
    """Indexa, filtra e formata glossarios globais e por anime sem importar Tkinter."""

    ARQUIVO_IGNORADO = "leia_me.txt"
    EXTENSAO_GLOSSARIO = ".txt"

    @staticmethod
    def ler_termos(caminho: str) -> list[str]:
        """Le termos nao vazios, ignorando comentarios; retorna lista vazia em falha de I/O."""
        try:
            with open(caminho, encoding="utf-8") as arq:
                return [linha.strip() for linha in arq if linha.strip() and not linha.startswith("#")]
        except (OSError, UnicodeDecodeError):
            return []

    @classmethod
    def carregar(
        cls,
        arquivo_global: str,
        pasta_glossarios: str,
        rotulo_global: str,
    ) -> dict[str, DadosGlossario]:
        """Monta o indice {nome: {caminho, termos, tipo}} com o glossario global primeiro."""
        glossarios: dict[str, DadosGlossario] = {}
        if arquivo_global and os.path.isfile(arquivo_global):
            glossarios[rotulo_global] = {
                "caminho": arquivo_global,
                "termos": cls.ler_termos(arquivo_global),
                "tipo": "global",
            }

        if pasta_glossarios and os.path.isdir(pasta_glossarios):
            for nome in sorted(os.listdir(pasta_glossarios)):
                minusculo = nome.lower()
                if not minusculo.endswith(cls.EXTENSAO_GLOSSARIO) or minusculo == cls.ARQUIVO_IGNORADO:
                    continue
                caminho = os.path.join(pasta_glossarios, nome)
                if not os.path.isfile(caminho):
                    continue
                glossarios[os.path.splitext(nome)[0]] = {
                    "caminho": caminho,
                    "termos": cls.ler_termos(caminho),
                    "tipo": "anime",
                }
        return glossarios

    @staticmethod
    def filtrar(nomes: Iterable[str], termo_busca: str) -> list[str]:
        """Filtra nomes por substring sem diferenciar maiusculas/minusculas."""
        termo = (termo_busca or "").strip().lower()
        return [nome for nome in nomes if termo in nome.lower()]

    @staticmethod
    def rotulo_botao(nome: str, dados: Mapping[str, Any]) -> str:
        """Formata o rotulo compacto do botao lateral com contagem de termos."""
        return f"{nome} [{len(dados.get('termos', []))}]"

    @staticmethod
    def termos_de(glossarios: Mapping[str, Mapping[str, Any]], nome: str) -> list[str]:
        """Retorna os termos de um glossario ou lista vazia se inexistente."""
        return list((glossarios.get(nome) or {}).get("termos", []))

    @staticmethod
    def texto_termos(termos: Iterable[str]) -> str:
        """Concatena termos para exibicao em caixa de texto somente leitura."""
        return "\n".join(termos)

    @staticmethod
    def primeiro(glossarios: Mapping[str, Any]) -> str | None:
        """Retorna o primeiro glossario indexado (selecao inicial) ou None."""
        return next(iter(glossarios), None)
