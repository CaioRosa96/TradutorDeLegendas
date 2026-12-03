import os
import sys
import tempfile
import threading
from unittest.mock import patch

# Adicionar raiz do projeto ao path para conseguir importar os módulos
sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))

from tradutor.cache import CacheTraducoes
from tradutor.orquestrador import OrquestradorTraducoes


def rodar_teste_mkv(caminho_mkv, idioma_origem_menu="auto", idioma_destino="pt") -> bool:
    """
    Testa o fluxo completo para um arquivo MKV.
    Valida extração, delegação de idioma, tradução e multiplexação.
    """
    if not os.path.exists(caminho_mkv):
        print(f"[ERRO] Arquivo não encontrado: {caminho_mkv}")
        print("Por favor, coloque um arquivo de vídeo (ex: video_teste.mkv) neste caminho para rodar o teste.")
        return False

    print("="*60)
    print(f" INICIANDO TESTE E2E PARA MKV: {os.path.basename(caminho_mkv)}")
    print("="*60)

    model = OrquestradorTraducoes()
    concluido = threading.Event()

    # Mockando a interface gráfica para ver os logs no console
    def mock_log(msg):
        print(f"[LOG] {msg}")

    def mock_progress(current, total):
        print(f"[PROGRES] {current}/{total}", end='\r')

    def mock_overwrite(nomes):
        print(f"\n[OVERWRITE] Conflito detectado para: {nomes}")
        # Retorna True simulando que o usuário aceitou sobrescrever
        return True

    def mock_finish():
        print("\n[SUCESSO] Pipeline do Orquestrador Concluído.")
        concluido.set()

    model.set_callbacks(
        log_cb=mock_log,
        progress_cb=mock_progress,
        ask_overwrite_cb=mock_overwrite,
        finish_cb=mock_finish
    )

    print(f"\n=> Enviando para o Orquestrador (Menu Src: {idioma_origem_menu} | Destino: {idioma_destino})\n")

    nome_base = os.path.splitext(caminho_mkv)[0]
    saida_esperada = f"{nome_base}_{idioma_destino.upper()}.mkv"
    legenda_trad = f"{nome_base}_{idioma_destino.upper()}.srt"
    sucesso = False

    try:
        with tempfile.TemporaryDirectory() as tmp_dir:
            db_temp = os.path.join(tmp_dir, "cache_e2e_mkv.db")
            with patch("tradutor.orquestrador.CacheTraducoes", side_effect=lambda *a, **kw: CacheTraducoes(db_path=db_temp)), \
                 patch("tradutor.tradutores.google.MotorTraducaoGoogle.translate", side_effect=lambda text, src_lang, dest_lang: f"[MOCK] {text}"):
                iniciado = model.start([caminho_mkv], idioma_origem=idioma_origem_menu, idioma_destino=idioma_destino, manter_legenda=True)
                if not iniciado:
                    raise RuntimeError("Orquestrador recusou iniciar o lote E2E.")
                if not concluido.wait(timeout=120):
                    model.stop()
                    raise TimeoutError("Timeout aguardando conclusão do pipeline E2E MKV.")

        # Validando o arquivo de saída
        print("\n" + "="*60)
        print(" RESULTADO DO TESTE")
        print("="*60)

        if os.path.exists(saida_esperada):
            print(f"[PASS] Arquivo final gerado com o nome correto: {os.path.basename(saida_esperada)}")
            print("-> Verifique acima se o LOG detectou o idioma correto da faixa e se não usou o idioma do menu!")
            sucesso = True
        else:
            print(f"[FAIL] Arquivo final NÃO foi encontrado onde era esperado:")
            print(f"       Esperado: {saida_esperada}")

            # Verifica se o bug antigo voltou
            saida_antiga = f"{nome_base}_PTBR.mkv"
            if os.path.exists(saida_antiga):
                print(f"[AVISO] O arquivo foi gerado com o sufixo ANTIGO (_PTBR.mkv)!")
    finally:
        # --- Limpeza Final ---
        print("\n[INFO] Limpando arquivos gerados pelo teste...")
        if os.path.exists(saida_esperada):
            os.remove(saida_esperada)
        if os.path.exists(legenda_trad):
            os.remove(legenda_trad)
        print("[INFO] Pasta de testes limpa.")

    return sucesso


if __name__ == "__main__":
    diretorio_teste = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    # Defina o caminho para o seu MKV de teste aqui
    # Exemplo: um episódio de anime com legenda embutida
    caminho_teste = os.path.join(diretorio_teste, "data", "VideoForTest.mkv")

    # Executa forçando a "preferência" errada no menu para ver se a inteligência de extração corrige
    ok = rodar_teste_mkv(caminho_teste, idioma_origem_menu="eng", idioma_destino="pt")
    if not ok:
        sys.exit(1)
