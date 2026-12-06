"""Gerador de notas da GitHub Release em PT-BR a partir do CHANGELOG.md."""
from __future__ import annotations

import argparse
import os
import re

_RE_SECAO_VERSAO = re.compile(r"^##\s+\[([^\]]+)\][^\n]*$")


def extrair_secao_changelog(texto_changelog: str, versao: str) -> str:
    """Extrai o corpo da secao correspondente a versao no formato Keep a Changelog."""
    ver_alvo = str(versao or "").strip().lstrip("vV")
    if not ver_alvo or not texto_changelog:
        return ""

    capturando = False
    coletadas: list[str] = []
    for linha in texto_changelog.splitlines():
        m = _RE_SECAO_VERSAO.match(linha.strip())
        if m:
            ver_cabecalho = m.group(1).strip().lstrip("vV")
            if capturando:
                break
            if ver_cabecalho == ver_alvo:
                capturando = True
            continue
        if capturando:
            coletadas.append(linha)

    while coletadas and (not coletadas[-1].strip() or coletadas[-1].strip() == "---"):
        coletadas.pop()
    while coletadas and not coletadas[0].strip():
        coletadas.pop(0)
    return "\n".join(coletadas).strip()


def gerar_notas_release(caminho_changelog: str, versao: str) -> str:
    """Gera o Markdown sobrio de notas da release com instrucoes de instalacao e SHA-256."""
    ver = str(versao or "").strip().lstrip("vV")
    conteudo_changelog = ""
    if caminho_changelog and os.path.isfile(caminho_changelog):
        with open(caminho_changelog, encoding="utf-8") as arq:
            conteudo_changelog = arq.read()

    secao = extrair_secao_changelog(conteudo_changelog, ver)
    partes = [
        secao
        if secao
        else f"### Novidades da v{ver}\n- Atualizacao de manutencao e melhorias gerais no Tradutor de Legendas."
    ]

    nome_setup = f"TradutorLegendas-v{ver}-Setup.exe"
    nome_zip = f"TradutorLegendas-v{ver}-win64.zip"
    bloco_instalacao = (
        "### Como Instalar ou Atualizar\n\n"
        f"- **Instalador Windows (Recomendado):** baixe e execute `{nome_setup}` "
        "(instala por usuario em `%LocalAppData%\\Programs\\TradutorLegendas` sem exigir administrador "
        "e preserva `.env`, `preferencias.json`, `cache_traducoes.db*`, `glossarios/` e `bin/` em upgrades).\n"
        f"- **Versao Portatil (`--onedir`):** baixe e extraia `{nome_zip}` em uma pasta com permissao de escrita "
        "e execute `TradutorLegendas.exe`.\n"
        "- **Verificacao de Integridade (`SHA256SUMS.txt`):** opcionalmente confira o hash no PowerShell:\n"
        "  ```powershell\n"
        f"  Get-FileHash .\\{nome_setup} -Algorithm SHA256\n"
        f"  Get-FileHash .\\{nome_zip} -Algorithm SHA256\n"
        "  ```\n"
        "- **Aviso do Windows SmartScreen:** por nao possuir certificado pago de assinatura digital, "
        "o Windows pode exibir um aviso na primeira execucao; clique em **Mais informacoes -> "
        "Executar assim mesmo** se desejar prosseguir."
    )
    partes.append(bloco_instalacao)
    return "\n\n---\n\n".join(partes).strip() + "\n"


def main() -> None:
    """Executa CLI de geracao de notas da release a partir do CHANGELOG.md."""
    parser = argparse.ArgumentParser(description="Gerador de notas da Release do Tradutor de Legendas")
    parser.add_argument("--versao", required=True, help="Versao SemVer alvo (ex.: 2.14.0)")
    parser.add_argument("--changelog", default="CHANGELOG.md", help="Caminho para o CHANGELOG.md")
    parser.add_argument("--saida", default="", help="Arquivo Markdown de saida (opcional)")
    args = parser.parse_args()

    texto = gerar_notas_release(args.changelog, args.versao)
    if args.saida:
        pasta = os.path.dirname(os.path.abspath(args.saida))
        if pasta:
            os.makedirs(pasta, exist_ok=True)
        with open(args.saida, "w", encoding="utf-8") as arq:
            arq.write(texto)
    else:
        print(texto)


if __name__ == "__main__":
    main()
