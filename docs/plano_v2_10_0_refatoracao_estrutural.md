# Plano de Implementacao — Passo 2 (v2.10.0: Refatoracao Estrutural e Manutenibilidade)

## Objetivo e Contexto

Este plano estabelece a refatoracao estrutural da versao **v2.10.0** do **TradutorLegendas26**, reduzindo complexidade ciclomatica e alinhando os modulos mais extensos do sistema ao limiar de ~200 linhas por arquivo (`perfil_caio §1`), sem alterar contratos publicos nem quebrar nenhum teste existente:

1. **Decompor `ServicoTraducao._traduzir_lote` (`tradutor/servico_traducao.py`):** hoje com ~222 linhas e tratamento duplicado de `ExcecaoDisjuntorAberto` em tres ramos distintos.
2. **Quebrar `executar_cli` (`tradutor/cli.py`):** hoje com ~269 linhas concentrando validacao, inspecao de video, pre-alimentacao AniList, execucao do pipeline e serializacao de saida.
3. **Dividir `ModalConfiguracoes` por abas (`tradutor/ui/modal_config.py`, 499 linhas) e separar `ManipuladorMkv` (`tradutor/manipulador_mkv.py`, 481 linhas):** isolar responsabilidades de UI e de midia mantendo fachadas finas 100% retrocompativeis.
4. **Organizar `docs/` e limpar branch remota obsoleta:** mover planos historicos concluidos para `docs/historico/` com indice centralizado e remover `origin/feat/interface-moderna-lossless`.

```mermaid
flowchart LR
    subgraph ServicoTraducao
        TL["_traduzir_lote (~45 linhas)"] --> PREP["_preparar_textos_lote"]
        TL --> N2["_tentar_cache_nivel2"]
        N2 --> SUB["_traduzir_sublote_pendente"]
        SUB --> FBP["_executar_fallback_pendentes"]
        TL --> FBS["_executar_fallback_sequencial"]
    end

    subgraph Midia
        MKV["ManipuladorMkv (fachada)"] --> INSP["midia/inspecao.py"]
        MKV --> EXTR["midia/extracao.py"]
        MKV --> MUX["midia/multiplexacao.py"]
    end

    subgraph ConfigUI
        MC["ModalConfiguracoes (fachada)"] --> AG["ui/config/aba_geral.py"]
        MC --> AS["ui/config/aba_sistema.py"]
        MC --> AB["ui/config/aba_sobre.py"]
    end
```

---

## Pontos para Revisao do Usuario

> [!IMPORTANT]
> **Preservacao estrita de contratos de testes existentes:**
> - `tests/unit/test_servico_traducao.py` chama `servico._traduzir_lote(executor, semaforo, lote_indices, subs, pbar_lock)` diretamente em varios testes; a assinatura e o comportamento de progresso/fallback serao preservados integralmente.
> - `tests/unit/test_config_e_modais.py` acessa atributos como `modal.sw_atualizacoes` e `modal._salvar_switches()` em `ModalConfiguracoes`; a fachada mantera propriedades/delegacoes compativeis.
> - `tests/unit/test_manipulador_midia.py` e `tests/unit/test_transcritor_whisper.py` fazem patch e chamadas diretas em `ManipuladorMkv.*` (inclusive `patch("tradutor.manipulador_mkv.subprocess.run")`); a classe `ManipuladorMkv` permanecera em `tradutor/manipulador_mkv.py` delegando para os novos modulos de `tradutor/midia/`.

> [!CAUTION]
> **Remocao da branch remota `origin/feat/interface-moderna-lossless`:** envolve acao destrutiva no remoto (`git push origin --delete`). So sera executada mediante confirmacao explicita do usuario no momento da aplicacao deste plano.

---

## Questoes em Aberto

> [!WARNING]
> **Q1 — Empacotamento dedicado de CLI console (`TradutorLegendas_CLI.exe`):**
> - Atualmente `packaging/build.py` compila com `--windowed`, o que funciona perfeitamente via `subprocess` com pipes redirecionados (integracao Omnime), mas nao imprime saida em terminal interativo do Windows quando chamado diretamente pelo usuario.
> - **Opcao A (Recomendada):** Manter o CLI via `python TradutorLegendas26.py --headless` e pipes do `.exe` principal, adicionando alvo opcional `--alvo cli` no `build.py` (sem publicar um terceiro `.exe` nas Releases por padrao, evitando aumentar o tamanho e o tempo do CI).
> - **Opcao B:** Publicar `TradutorLegendas_CLI.exe` (compilado com `--console`) tambem no `.github/workflows/release.yml`.

---

## Alteracoes Propostas

### 1. Decomposicao de `ServicoTraducao` (`tradutor/servico_traducao.py`)

#### [MODIFY] `tradutor/servico_traducao.py`
Extrair etapas coesas de `_traduzir_lote` (reduzindo de ~222 para ~45 linhas) e centralizar utilitarios repetidos:
- `@staticmethod _eh_erro_disjuntor(exc: Exception) -> bool`: unifica a checagem `isinstance(exc, ExcecaoDisjuntorAberto) or "circuit breaker" in str(exc).lower() or "disjuntor" in str(exc).lower()`.
- `@staticmethod _preparar_textos_lote(subs, lote_indices: list[int]) -> list[str]`: normaliza quebras `\r\n`, `\n` e espacamento de `\N`/`\n`.
- `@staticmethod _normalizar_linhas_traduzidas(texto: str, esperado: int) -> list[str]`: executa `split("\n")` removendo apenas eventual newline residual no final sem descartar linhas legitimamente vazias.
- `_avancar_progresso(self, pbar_lock, quantidade: int) -> None`: elimina os 4 blocos repetidos de `with pbar_lock: ...`.
- `async _tentar_cache_nivel2(...) -> bool`: consulta `get_many`, aplica hits completos (retornando `True`) ou delega hits parciais para `_traduzir_sublote_pendente(...)`.
- `async _traduzir_sublote_pendente(...) -> bool`: traduz somente linhas ausentes do cache Nivel 2, persiste via `put_many` seguro e, em divergencia de linhas, aciona `_executar_fallback_pendentes(...)`.
- `async _executar_fallback_pendentes(...) -> None`: fallback item a item restrito aos pendentes preservando `acertos_parciais`.
- `async _executar_fallback_sequencial(...) -> None`: fallback linha a linha para o lote inteiro quando ha dessincronia no bloco completo, respeitando cancelamento, disjuntor e `consultou_rede` antes do `asyncio.sleep`.

**Meta de tamanho:** `tradutor/servico_traducao.py` abaixo de ~260 linhas, com nenhum metodo acima de 55 linhas.

---

### 2. Modularizacao do Headless CLI (`tradutor/cli.py`)

#### [MODIFY] `tradutor/cli.py`
Quebrar `executar_cli` (~269 linhas) em funcoes puras, pequenas e testaveis isoladamente:
- `_criar_resultado(...) -> ResultadoExecucaoCli`: factory enxuta eliminando os blocos repetidos de instanciacao de `ResultadoExecucaoCli`.
- `_validar_entrada(args, input_path, inicio_tempo) -> tuple[str, str, bool] | ResultadoExecucaoCli`: valida idioma destino (`Idiomas.normalizar_destino`), existencia do arquivo e identifica `is_video`.
- `_validar_precondicoes_video(input_path, src_norm, dest_norm, args, inicio_tempo) -> ResultadoExecucaoCli | None`: verifica dependencias externas, `--skip-if-target-exists` e presenca de legendas/Whisper.
- `_enriquecer_glossario_cli(input_path, args, log) -> int`: isola a chamada opcional a `anilist.auto_alimentar` e contagem de termos.
- `_executar_pipeline_cli(input_path, is_video, src_norm, dest_norm, args, glossary_count, inicio_tempo, log) -> ResultadoExecucaoCli`: monta `ConfiguracaoPipeline`, invoca `FabricaProcessadores.get_processor(...)` e mapeia `ExcecaoDisjuntorAberto` / excecoes genericas para `CodigoSaidaCli`.
- `executar_cli(args_list)`: permanece como orquestrador linear de ~35 linhas.

#### [MODIFY] `packaging/build.py` *(se Opcao A da Q1 for aprovada)*
- Adicionar escolha opcional `"cli"` em `--alvo` (compilando `TradutorLegendas26.py` com `--console` sob nome `TradutorLegendas_CLI` apenas quando explicitamente solicitado).

---

### 3. Divisao de `ModalConfiguracoes` por Abas (`tradutor/ui/`)

#### [NEW] `tradutor/ui/config/__init__.py`
- Exporta `FabricaComponentesConfig`, `AbaGeralConfig`, `AbaSistemaConfig`, `AbaSobreConfig`.

#### [NEW] `tradutor/ui/config/componentes.py`
- Centraliza os metodos de fabrica DRY extraidos de `ModalConfiguracoes`: `criar_frame_card`, `criar_dropdown`, `criar_botao`, `criar_label_secao`, `criar_switch` (~95 linhas).

#### [NEW] `tradutor/ui/config/aba_geral.py`
- Encapsula `AbaGeralConfig` (~130 linhas): selecao de idioma da UI, switches de preferencias (`sw_som`, `sw_pasta`, `sw_anilist`, `sw_atualizacoes`, `sw_forcar_whisper`), `PainelSeletorWhisper`, `salvar_switches()` e `redefinir_textos()`.

#### [NEW] `tradutor/ui/config/aba_sistema.py`
- Encapsula `AbaSistemaConfig` (~150 linhas): status e configuracao de MKVToolNix (`ModalDependencias` / selecao manual), politica de sobrescrita, politica de formato de saida de video, metricas/limpeza de `CacheTraducoes` e `redefinir_textos()`.

#### [NEW] `tradutor/ui/config/aba_sobre.py`
- Encapsula `AbaSobreConfig` (~120 linhas): versao via `InfoVersao.formatar_rotulo_sobre`, links de repositorio/autor, checagem assincrona de atualizacao via `VerificadorAtualizacao` e `redefinir_textos()`.

#### [MODIFY] `tradutor/ui/modal_config.py`
- Reduzido para ~110 linhas: instancia `CTkTabview`, compoe as 3 abas especializadas, coordena troca dinamica de idioma (`_redefinir_textos`) e expoe propriedades/delegacoes retrocompativeis (`sw_atualizacoes`, `sw_som`, `sw_pasta`, `sw_anilist`, `sw_forcar_whisper`, `painel_whisper`, `_salvar_switches`, `_cache`).

---

### 4. Separacao de Responsabilidades em `ManipuladorMkv` (`tradutor/midia/`)

#### [NEW] `tradutor/midia/__init__.py`
- Reexporta os servicos coesos de inspecao, extracao e multiplexacao.

#### [NEW] `tradutor/midia/inspecao.py`
- ~150 linhas: deteccao de codecs de legenda e audio (`detectar_formato`, `detectar_formato_audio`), `listar_trilhas`, `listar_idiomas_legendas`, `identificar_mkvs_sem_legenda`, `selecionar_trilha` e `selecionar_trilha_audio`.

#### [NEW] `tradutor/midia/extracao.py`
- ~140 linhas: `extrair_trilha`, `extrair_legenda` e `extrair_audio` (com suporte a WAV 16 kHz mono via FFmpeg e fallback `mkvextract`).

#### [NEW] `tradutor/midia/multiplexacao.py`
- ~130 linhas: `embutir_legenda` para `.mkv` (`mkvmerge` + fallback FFmpeg), `.mp4` (`mov_text`) e `.webm` (`webvtt`), incluindo limpeza defensiva de arquivo parcial em erro.

#### [MODIFY] `tradutor/manipulador_mkv.py`
- Mantido como fachada estatica fina (~80 linhas) preservando integralmente todos os metodos de `ManipuladorMkv` (`_detectar_formato`, `_detectar_formato_audio`, `_localizar_ffmpeg`, `listar_trilhas`, `extrair_trilha`, `listar_idiomas_legendas`, `identificar_mkvs_sem_legenda`, `extrair_legenda`, `extrair_audio`, `_selecionar_trilha`, `_selecionar_trilha_audio`, `embutir_legenda`), garantindo compatibilidade com mocks existentes (`patch("tradutor.manipulador_mkv.subprocess.run")` ou `patch.object(ManipuladorMkv, ...)`) ao repassar explicitamente o executor `subprocess.run` ou atualizar os pontos de patch nos testes unitarios.

---

### 5. Governanca de `docs/` e Limpeza de Branch Remota

#### [NEW] `docs/INDICE.md`
- Indice enxuto separando **Planos Ativos (Roadmap)** (`plano_v2_9_4...`, `plano_v2_10_0...`, `plano_v2_11_0...`) e **Documentos Historicos Arquivados** (`docs/historico/`).

#### Movimentacao para `docs/historico/` (via `git mv`)
- `00_plano_mestre_antigravity.md`, `01_etapa1_p0_integridade_e_corrupcao.md`, `02_etapa2_p1_resiliencia_e_concorrencia.md`, `03_etapa3_p2_performance_cpu_sqlite_cache.md`, `04_etapa4_p3_contratos_cancelamento_higiene.md`, `planejamento_correcoes_arquiteturais_argon.md`, `planejamento_whisper_argon.md`, `planejamento_desacoplamento_mkvtoolnix.md`, `planejamento_reorganizacao_commits.md`, `plano_desacoplamento_gpl_dependencias.md`, `auditoria_commits_e_evolucao.md`, `analise_inspiracoes_abretela.md`.

#### Limpeza de branch remota *(somente apos aprovacao explicita)*
```powershell
git push origin --delete feat/interface-moderna-lossless
git fetch --prune
```

---

## Plano de Verificacao

### Testes Automatizados
1. **Validacao de integridade de refatoracao (suite completa):**
   ```powershell
   .\venv\Scripts\pytest.exe tests\unit -v
   ```
   Criterio: 100% dos testes aprovados, incluindo todos os testes unitarios de `ServicoTraducao`, `cli.py`, `ModalConfiguracoes` e `ManipuladorMkv`.
2. **Novos testes unitarios focados nos modulos extraidos:**
   - Testes unitarios diretos das funcoes puras de `cli.py` (`_validar_entrada`, `_validar_precondicoes_video`, `_criar_resultado`).
   - Testes unitarios dos helpers de `ServicoTraducao` (`_eh_erro_disjuntor`, `_normalizar_linhas_traduzidas`).
   - Testes unitarios de `tradutor/midia/{inspecao,extracao,multiplexacao}.py` e da fachada `ManipuladorMkv`.
3. **Verificacao de metrica de tamanho (limiar ~200 linhas):**
   Executar checagem AST/contagem de linhas confirmando reducao efetiva em `servico_traducao.py`, `cli.py`, `modal_config.py` e `manipulador_mkv.py`.
4. **Teste E2E offline:**
   ```powershell
   .\venv\Scripts\python.exe tests\e2e\test_srt_lote.py
   ```

### Verificacao Manual
1. Abrir a interface grafica (`.\venv\Scripts\python.exe TradutorLegendas26.py`), abrir **Configuracoes**, alternar entre as 3 abas (`Geral`, `Sistema`, `Sobre`), trocar o idioma da interface e verificar que todos os textos, switches, status do MKVToolNix e checagem de atualizacao continuam funcionando sem erros no console/log.
2. Conferir `git status --short --branch` (sem commits automaticos).
