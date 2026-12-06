import json
import os
import sys
import tempfile
import time

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))

os.environ.setdefault(
    "TRADUTOR_LOG_DIR",
    os.path.join(tempfile.gettempdir(), "TradutorLegendas26_e2e_logs"),
)

import pysubs2

from tradutor.orquestrador import OrquestradorTraducoes


def _configurar_mocks_e2e():
    """Isola API Google, AniList e banco SQLite para execução E2E determinística."""
    from unittest.mock import patch

    from tradutor.cache import CacheTraducoes as _CacheReal

    temp_dir_cache = tempfile.TemporaryDirectory()
    db_e2e_path = os.path.join(temp_dir_cache.name, "cache_e2e_temp.db")
    patchers = [
        patch(
            "tradutor.servico_traducao.CacheTraducoes",
            side_effect=lambda *args, **kwargs: _CacheReal(db_path=db_e2e_path),
        ),
        patch(
            "tradutor.tradutores.google.MotorTraducaoGoogle.translate",
            side_effect=lambda text, src_lang, dest_lang: "\n".join(
                f"[MOCK] {linha}" for linha in text.split("\n")
            ),
        ),
        patch("alimentar_glossario.auto_alimentar", return_value=None),
        patch("tradutor.anilist.auto_alimentar", return_value=None),
        patch("tradutor.glossario_port.AdaptadorAniListGraphQL.buscar_nomes_proprios", return_value=[]),
    ]
    for patcher in patchers:
        patcher.start()
    return patchers, temp_dir_cache


def _avaliar_legenda_traduzida(destino: str, textos_originais: list[str]) -> dict:
    """Compara o arquivo traduzido gerado com os diálogos originais."""
    if not os.path.exists(destino):
        print(f"\n[FALHA] Arquivo {destino} não foi gerado.")
        return {"status": "FALHA"}

    traduzido_subs = pysubs2.load(destino)
    linhas_alteradas = 0
    detalhes = []
    for i, sub in enumerate(traduzido_subs):
        original = textos_originais[i] if i < len(textos_originais) else ""
        traduzido = sub.text
        if original.strip() != traduzido.strip():
            linhas_alteradas += 1
        detalhes.append({"indice": i + 1, "original": original, "traduzido": traduzido})

    porcentagem = (linhas_alteradas / len(traduzido_subs)) * 100 if len(traduzido_subs) > 0 else 0
    return {
        "linhas_processadas": len(traduzido_subs),
        "linhas_alteradas": linhas_alteradas,
        "porcentagem_traducao": f"{porcentagem:.2f}%",
        "status": "SUCESSO",
        "detalhes": detalhes,
    }


def rodar_teste():
    print("=" * 50)
    print(" INICIANDO AMBIENTE DE TESTES MASSIVOS ")
    print("=" * 50)

    model = OrquestradorTraducoes()
    patchers, temp_dir_cache = _configurar_mocks_e2e()

    def mock_finish():
        print("\n[SUCESSO] Pipeline do Orquestrador Concluído.")
        model.stop()

    model.set_callbacks(
        log_cb=lambda msg: print(f"[LOG] {msg}"),
        progress_cb=lambda current, total: print(f"[PROGRES] {current}/{total}", end="\r"),
        ask_overwrite_cb=lambda nomes: (print(f"[OVERWRITE] Sobrescrevendo: {nomes}") or True),
        finish_cb=mock_finish,
    )

    diretorio_teste = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    diretorio_legendas = os.path.join(diretorio_teste, "data", "legendas")

    import re

    arquivos = [
        f for f in os.listdir(diretorio_legendas)
        if f.endswith(".srt") and not re.search(r"_[A-Za-z].*\.srt$", f)
    ]
    if not arquivos:
        print("[AVISO] Nenhuma legenda original encontrada na pasta 'legendas'.")
        return

    mapa_idiomas_srt = {
        "Frances": "fra", "Alemao": "ger", "Russo": "rus",
        "Japones": "jpn", "Chines": "chi", "Coreano": "kor",
        "Ingles": "eng", "Portugues": "por",
    }
    relatorio_geral = {}
    arquivos_gerados = []

    for arquivo in arquivos:
        origem = os.path.join(diretorio_legendas, arquivo)
        nome_base = arquivo.rsplit(".", 1)[0]
        destino = os.path.join(diretorio_legendas, f"{nome_base}_PT.srt")
        arquivos_gerados.append(destino)
        idioma_pref = mapa_idiomas_srt.get(nome_base, "auto")

        try:
            textos_originais = [s.text for s in pysubs2.load(origem)]
        except Exception as e:
            print(f"[ERRO] Falha ao ler {arquivo}: {e}")
            continue

        print(f"\n=> Enviando {arquivo} para o Orquestrador (src_esperado: {idioma_pref})\n")
        model.start([origem], idioma_origem=idioma_pref, idioma_destino="pt", manter_legenda=True)
        while model._is_running:
            time.sleep(0.2)

        relatorio_geral[arquivo] = _avaliar_legenda_traduzida(destino, textos_originais)

    relatorio_path = os.path.join(diretorio_teste, "output", "relatorio_teste_massivo.json")
    os.makedirs(os.path.dirname(relatorio_path), exist_ok=True)
    with open(relatorio_path, "w", encoding="utf-8") as f:
        json.dump(relatorio_geral, f, indent=4, ensure_ascii=False)

    for caminho_gerado in arquivos_gerados:
        if os.path.exists(caminho_gerado):
            try:
                os.remove(caminho_gerado)
            except OSError:
                pass

    for patcher in patchers:
        patcher.stop()
    temp_dir_cache.cleanup()

    print(f"\n[ANALISE PRONTA] Relatório geral salvo em: {relatorio_path}")

if __name__ == "__main__":
    rodar_teste()
