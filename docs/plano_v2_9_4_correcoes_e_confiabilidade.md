# Plano de Implementacao — Passo 1 (v2.9.4: Correcoes Pontuais e Confiabilidade)

## Objetivo e Contexto

Este plano detalha as correcoes de curto prazo para a versao **v2.9.4** do **TradutorLegendas26**, focando em confiabilidade operacional, prevencao de travamentos silenciosos e estabilidade de dependencias apos o fechamento da `v2.9.3`:

1. **Corrigir deadlock e contaminacao de cache em `tests/e2e/test_mkv.py`:** o script define `model._is_running = True` antes de chamar `model.start(...)`, fazendo `OrquestradorTraducoes.start()` retornar `False` sem iniciar thread e travando `while model._is_running:` em loop infinito; alem disso, escreve `[MOCK]` no `cache_traducoes.db` real do projeto e nao encerra `patcher.stop()`.
2. **Corrigir gravacao indevida de `.req_cache` em `iniciar.bat`:** o script executa `copy /y requirements.txt venv\.req_cache` mesmo quando o `pip install` falha, induzindo inicializacoes futuras a pular a instalacao de dependencias ausentes.
3. **Alinhar mapeamento de trilhas de legenda em conteineres nao-MKV (`.mp4`/`.webm`) em `tradutor/manipulador_mkv.py`:** `extrair_trilha()` repassa o `track_id` do `mkvmerge -J` diretamente para `-map 0:{track_id}` do FFmpeg, o que pode extrair a faixa errada quando o conteiner contem trilhas de timecode, dados ou capitulos ignoradas pelo `mkvmerge`.
4. **Fixar faixas de versao seguras em `requirements.txt` e definir o futuro de `tradutor/interface_classica.py`:** evitar quebras silenciosas no CI por atualizacoes incompatíveis nao fixadas e eliminar dividas/efeitos colaterais da interface classica.

Todas as correcoes de codigo seguirao a disciplina **Regression-First** (`regression-test-enforcer`): reproduzir a falha em teste automatizado isolado (Red) antes de alterar o codigo produtivo (Green).

---

## Pontos para Revisao do Usuario

> [!IMPORTANT]
> **Decisao sobre `tradutor/interface_classica.py`:** a interface classica ainda gera executavel dedicado (`TradutorLegendas_Classico.exe`) no workflow de Release, mas apresenta efeito colateral global no `import` (`ctk.set_appearance_mode("Dark")`), titulo hardcoded fora de `InfoVersao`, filtros restritos a `.mkv/.ass/.srt/.txt` e sincronizacao manual via `threading.Event`. Antes da execucao, confirme se prefere **atualiza-la** na `v2.9.4` ou **marca-la como obsoleta** para remocao na `v3.0.0`.

> [!NOTE]
> **Compatibilidade com Python 3.11/3.12 mantida na v2.9.4:** `googletrans==4.0.0-rc1` permanece fixado nesta versao menor; a substituicao completa para destravar Python 3.13+ esta planejada separadamente em `docs/plano_v2_11_0_python313_e_motores_plugaveis.md`.

---

## Questoes em Aberto

> [!WARNING]
> **Q1 — Estrategia para `tradutor/interface_classica.py`:**
> - **Opcao A (Recomendada):** Atualizar `interface_classica.py` na `v2.9.4` (mover `set_appearance_mode`/`set_default_color_theme` para `__init__`, usar `InfoVersao.titulo_janela(...)`, adicionar suporte multi-conteiner `.mp4/.webm/.avi/.wmv` nos seletores e adotar `SincronizadorModalThread`).
> - **Opcao B:** Manter congelada com aviso de depreciacao na `v2.9.4` e remover o alvo `TradutorLegendas_Classico.exe` na `v3.0.0`.
>
> **Q2 — Inclusao de `test_mkv.py` no CI (`.github/workflows/tests.yml`):**
> - **Opcao A (Recomendada):** Manter `test_mkv.py` como E2E manual/local (pois exige MKVToolNix + video real) e adicionar um teste de integracao E2E leve em `tests/unit/` com `FakeManipuladorMidia` cobrindo o ciclo completo `OrquestradorTraducoes -> ProcessadorMkv -> ServicoTraducao -> embutir_legenda` no CI.
> - **Opcao B:** Instalar MKVToolNix via Chocolatey/winget no runner do GitHub Actions e gerar um MKV sintetico de 1 segundo para rodar `test_mkv.py` no CI.

---

## Alteracoes Propostas

### 1. Correcao do Teste E2E de MKV (`tests/e2e/`)

#### [MODIFY] `tests/e2e/test_mkv.py`
- Remover `model._is_running = True` antes de `model.start(...)` para permitir que `OrquestradorTraducoes.start()` inicie a thread trabalhadora normalmente.
- Substituir o loop `while model._is_running: time.sleep(1)` por `threading.Event` sinalizado em `mock_finish()` com timeout defensivo (`concluido.wait(timeout=120)`).
- Isolar `CacheTraducoes` em `tempfile.TemporaryDirectory()` via patch de `tradutor.orquestrador.CacheTraducoes` (impedindo escrita de `[MOCK]` no banco real `cache_traducoes.db`).
- Envolver a execucao em `try / finally` garantindo `patcher.stop()` (via context manager `with patch(...)`) e limpeza de arquivos temporarios mesmo em caso de excecao.
- Retornar codigo de saida nao zero (`sys.exit(1)`) se o arquivo de saida esperado nao for gerado.

```python
concluido = threading.Event()

def mock_finish():
    print("\n[SUCESSO] Pipeline do Orquestrador Concluído.")
    concluido.set()

with tempfile.TemporaryDirectory() as tmp_dir:
    db_temp = os.path.join(tmp_dir, "cache_e2e_mkv.db")
    with patch("tradutor.orquestrador.CacheTraducoes", side_effect=lambda *a, **kw: CacheTraducoes(db_path=db_temp)), \
         patch("tradutor.tradutores.google.MotorTraducaoGoogle.translate", side_effect=lambda text, src_lang, dest_lang: f"[MOCK] {text}"):
        iniciado = model.start([caminho_mkv], idioma_origem=idioma_origem_menu, idioma_destino=idioma_destino, manter_legenda=True)
        assert iniciado is True, "Orquestrador recusou iniciar o lote E2E."
        if not concluido.wait(timeout=120):
            model.stop()
            raise TimeoutError("Timeout aguardando conclusao do pipeline E2E MKV.")
```

---

### 2. Confiabilidade na Inicializacao Windows (`iniciar.bat`)

#### [MODIFY] `iniciar.bat`
- Validar `if errorlevel 1` tambem apos o fallback `--trusted-host` do `pip install` antes de copiar `requirements.txt` para `venv\.req_cache`.
- Caso ambas as tentativas de `pip install` falhem, exibir erro claro, nao gravar `.req_cache` e encerrar com `exit /b 1` (evitando iniciar o app sem dependencias ou mascarar o erro nas proximas execucoes).

```bat
fc /b requirements.txt venv\.req_cache >nul 2>&1
if errorlevel 1 (
    echo [INFO] Instalando/atualizando dependencias...
    pip install -r requirements.txt
    if errorlevel 1 (
        echo [AVISO] Falha SSL detectada. Tentando contingencia para rede corporativa...
        pip install --trusted-host pypi.org --trusted-host pypi.python.org --trusted-host files.pythonhosted.org -r requirements.txt
        if errorlevel 1 (
            echo [ERRO] Nao foi possivel instalar as dependencias de requirements.txt.
            pause
            exit /b 1
        )
    )
    copy /y requirements.txt venv\.req_cache >nul
) else (
    echo [INFO] Dependencias atualizadas. Pulando instalacao...
)
```

---

### 3. Mapeamento Seguro de Trilhas Nao-MKV (`tradutor/`)

```mermaid
flowchart TD
    IN["extrair_trilha(arquivo, track_id, destino)"] --> CHK{"Extensao e .mkv?"}
    CHK -->|Sim| MKVEX["mkvextract tracks arquivo track_id:destino"]
    CHK -->|Nao| RES["Resolver indice relativo da legenda (sub_idx)"]
    RES --> FF1["FFmpeg: -map 0:s:sub_idx (quando sub_idx resolvido)"]
    FF1 -->|returncode == 0| OK["Retorna destino"]
    FF1 -->|falha| FF2["Fallback FFmpeg: -map 0:track_id"]
    FF2 -->|returncode == 0| OK
    FF2 -->|falha| ERR["ValueError: Nenhuma legenda compativel extraida"]
```

#### [MODIFY] `tradutor/manipulador_mkv.py`
- Adicionar metodo auxiliar `_resolver_indice_legenda_ffmpeg(caminho_arquivo: str, track_id: int) -> int | None`:
  - Inspeciona as trilhas via `listar_trilhas(caminho_arquivo)` (ou `info` ja carregado em `extrair_legenda`) e calcula o indice ordinal `0..N-1` da trilha `track_id` entre as trilhas do tipo `"subtitles"`.
- Atualizar `extrair_trilha(caminho_mkv: str, track_id: int, caminho_destino: str, indice_legenda: int | None = None) -> str`:
  - Para arquivos nao-MKV (`.mp4`, `.webm`, `.avi`, `.wmv`):
    - Se `indice_legenda is None`, tenta resolver via `_resolver_indice_legenda_ffmpeg(caminho_mkv, track_id)`.
    - Prioriza `-map 0:s:{indice_legenda}` no FFmpeg (imune a trilhas extras `tmcd`/dados/capitulos ignoradas pelo `mkvmerge`).
    - Caso `indice_legenda` seja `None` ou o primeiro comando falhe, tenta fallback `-map 0:{track_id}` antes de lancar `ValueError`.
  - Manter assinatura retrocompativel (`indice_legenda` opcional com default `None`).
- Em `extrair_legenda()`, calcular e repassar o indice ordinal da trilha de legenda selecionada para `extrair_trilha(...)` sem necessidade de segunda chamada a `mkvmerge -J`.

---

### 4. Faixas de Versao e Interface Classica (`requirements.txt`, `tradutor/interface_classica.py`)

#### [MODIFY] `requirements.txt`
- Fixar faixas seguras compativeis com Python 3.11/3.12 para evitar quebras imprevistas no CI:
```text
googletrans==4.0.0-rc1
customtkinter>=5.2.0,<6.0.0
pysubs2>=1.6.0,<2.0.0
tkinterdnd2==0.6.3
requests>=2.31.0,<3.0.0
pytest>=8.0.0,<10.0.0
pytest-asyncio>=0.23.0,<2.0.0
pytest-mock>=3.14.0,<4.0.0
pyinstaller>=6.0.0,<7.0.0
```

#### [MODIFY] `tradutor/interface_classica.py` *(se Opcao A da Q1 for aprovada)*
- Remover chamadas de efeito colateral no nivel do modulo (`ctk.set_appearance_mode("Dark")` e `ctk.set_default_color_theme("blue")` nas linhas 15-16), movendo-as para `__init__` apenas quando necessario.
- Substituir o titulo hardcoded na linha 38 por `InfoVersao.titulo_janela("Tradutor Automático de Legendas")`.
- Alinhar extensoes aceitas em `_select_files()` e `_on_files_dropped()` com `FabricaProcessadores.EXTENSOES_VIDEO + FabricaProcessadores.EXTENSOES_LEGENDA` (`.mkv`, `.mp4`, `.webm`, `.avi`, `.wmv`, `.ass`, `.srt`, `.txt`).
- Substituir o boilerplate manual de `threading.Event` em `ask_overwrite()` por `SincronizadorModalThread.executar_dialogo(...)` (`perfil_caio §4`).

#### [MODIFY] `tradutor/versao.py`, `CHANGELOG.md`, `README.md`, `AGENTS.md`
- Atualizar `InfoVersao.NUMERO` para `"2.9.4"` e registrar a secao `## [2.9.4]` no `CHANGELOG.md` apenas durante a execucao aprovada.

---

### 5. Testes de Regressao (Red -> Green)

#### [MODIFY] `tests/unit/test_manipulador_midia.py`
- `test_extrair_trilha_mp4_usa_mapeamento_relativo_legenda_ffmpeg`: simula um `.mp4` com trilha de dados/timecode antes da legenda (`id=0` video, `id=1` audio, `id=2` data/tmcd, `id=3` subtitles) e garante que `ManipuladorMkv.extrair_trilha(..., track_id=3, ...)` invoca FFmpeg com `-map 0:s:0` em vez de depender de `-map 0:3`.
- `test_extrair_trilha_mp4_fallback_para_track_id_quando_sem_indice`: valida fallback defensivo para `-map 0:{track_id}` quando `listar_trilhas` retorna vazio.

#### [MODIFY] `tests/unit/test_boost_regressoes.py`
- `test_v294_e2e_mkv_nao_seta_is_running_antes_do_start`: valida que `rodar_teste_mkv` nao trava em deadlock com `_is_running = True` previo e isola o cache SQLite em diretorio temporario.
- `test_v294_interface_classica_sem_efeito_colateral_no_import_e_multi_conteiner` *(se Opcao A aprovada)*: garante que importar `interface_classica` nao altera tema global e que aceita `.mp4`/`.webm`.
- `test_v294_iniciar_bat_so_grava_req_cache_apos_pip_ok`: valida estaticamente a guarda de `errorlevel` antes de `copy /y requirements.txt venv\.req_cache`.

---

## Plano de Verificacao

### Testes Automatizados
1. **Fase Red (antes das alteracoes de producao):**
   ```powershell
   .\venv\Scripts\pytest.exe tests\unit\test_manipulador_midia.py tests\unit\test_boost_regressoes.py -v
   ```
   Confirmar falha controlada nos novos testes.
2. **Fase Green (suite unitaria completa):**
   ```powershell
   .\venv\Scripts\pytest.exe tests\unit -v
   ```
   Criterio: 100% passed (355 existentes + novos testes da v2.9.4).
3. **Teste E2E Offline SRT:**
   ```powershell
   .\venv\Scripts\python.exe tests\e2e\test_srt_lote.py
   ```
   Criterio: exit code 0 nos 8 idiomas.

### Verificacao Manual
1. Executar `.\venv\Scripts\python.exe tests\e2e\test_mkv.py` localmente com `tests\data\VideoForTest.mkv` presente e confirmar conclusao sem travamento e sem insercao de `[MOCK]` no `cache_traducoes.db` da raiz.
2. Testar `iniciar.bat` em um ambiente sem `.req_cache` para validar instalacao limpa e comportamento em falha de rede simulada.
3. Conferir `git status --short --branch` antes de qualquer commit (sem commits automaticos).
