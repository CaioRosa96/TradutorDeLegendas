# Plano de Implementacao — Passo 3 (v2.11.0: Python 3.13+ e Motores Plugaveis)

## Objetivo e Contexto

Este plano define a evolucao estrategica da versao **v2.11.0** do **TradutorLegendas26**, resolvendo o maior risco de ecossistema atual do projeto e expandindo a arquitetura hexagonal de traducao:

1. **Substituir `googletrans==4.0.0-rc1` (destravar Python 3.13/3.14):** `googletrans==4.0.0-rc1` (release candidate de 2020) fixa `httpx==0.13.3`, que executa `import cgi` — modulo removido no Python 3.13. Como o projeto ja isola motores atras do contrato `ITradutor` (`tradutor/tradutores/base.py`), a substituicao por um adaptador moderno sobre `httpx>=0.27.0,<1.0.0` elimina o `DeprecationWarning`, remove a dependencia obsoleta e habilita matriz Python `3.11`, `3.12` e `3.13` no CI.
2. **Arquitetura multi-provedor plugavel sobre `ITradutor`:** habilitar motores opcionais (DeepL, Gemini API e LLM local/remoto via endpoint compativel com OpenAI como Ollama/LM Studio) mantendo o motor Google gratuito como padrao sem exigir configuracao do usuario comum.
3. **Seguranca por padrao (`perfil_caio §2`) e isolamento de cache:** chaves de API lidas exclusivamente de variaveis de ambiente / `.env` local (nunca em `preferencias.json` em texto claro nem em logs) e isolamento de cache SQLite por provedor preservando 100% do cache legado do Google.

```mermaid
flowchart LR
    CFG["ConfiguracaoPipeline\n(provedor_traducao, modelo_traducao)"] --> FAB["FabricaTradutores"]
    ENV[".env / Variaveis de Ambiente\n(TDL_*_API_KEY)"] -.->|"chaves nunca em preferencias.json"| FAB
    FAB --> G["MotorTraducaoGoogle\n(httpx moderno - padrao)"]
    FAB --> D["MotorTraducaoDeepL\n(REST httpx)"]
    FAB --> GM["MotorTraducaoGemini\n(Gemini API)"]
    FAB --> OA["MotorTraducaoOpenAICompat\n(Ollama / LM Studio / OpenAI)"]
    G & D & GM & OA --> CB["DisjuntorRede\n(Half-Open + Jitter compartilhavel)"]
    G & D & GM & OA --> IT["Contrato ITradutor"]
```

---

## Pontos para Revisao do Usuario

> [!IMPORTANT]
> **Politica de seguranca de credenciais (`perfil_caio §2`):** nenhuma chave de API (DeepL, Gemini ou OpenAI) sera gravada em texto claro em `preferencias.json` ou versionada no Git. O fluxo padrao lera variaveis de ambiente (com suporte a `.env` listado no `.gitignore` e `.env.example` versionado sem segredos). Erros HTTP `401`/`403` falharao imediatamente sem retentativa (`perfil_caio §3`) e sem vazar cabecalhos de autenticacao nos logs.

> [!IMPORTANT]
> **Retrocompatibilidade do `cache_traducoes.db` existente:**
> - Para o provedor padrao `"google"`, a formula de hash SHA-256 permanecera **identica** (`f"{src_lang}_{dest_lang}_{texto}"`), garantindo aproveitamento de 100% do cache ja acumulado pelos usuarios da serie v2.x.
> - Para provedores alternativos (`"deepl"`, `"gemini"`, `"openai_compat"`), o hash incluira o identificador do provedor/modelo (`f"{provedor}:{modelo}_{src_lang}_{dest_lang}_{texto}"`), evitando colisao entre traducoes literais e traducoes contextuais por LLM.

> [!NOTE]
> **Compatibilidade total para usuario final, CLI e cache (Minor v2.11.0):** nao ha breaking change para o usuario final, integracoes externas ou formato do banco SQLite. Apenas testes unitarios internos que faziam `patch("tradutor.tradutores.google.Translator")` deverao ser atualizados para mockar a camada de transporte `httpx.Client` do novo `MotorTraducaoGoogle`.

---

## Questoes em Aberto

> [!WARNING]
> **Q1 — Quais provedores adicionais incluir ja na v2.11.0 inicial?**
> - **Opcao A (Recomendada):** Entregar `google` (novo adaptador `httpx` moderno) + `gemini` + `openai_compat` (Ollama/LM Studio/OpenAI) + `deepl` na arquitetura plugavel, todos sob `httpx` puro sem adicionar SDKs pesados ao `requirements.txt` (mantendo executavel PyInstaller enxuto).
> - **Opcao B:** Entregar primeiro `google` (`httpx` moderno) + `openai_compat` (cobrindo LLMs locais e APIs compativeis) na v2.11.0 e adicionar `deepl`/`gemini` em v2.12.0.
>
> **Q2 — Armazenamento opcional de chaves pela interface grafica:**
> - **Opcao A (Recomendada para v2.11.0):** Configurar chaves via `.env` / variaveis de ambiente, exibindo na UI apenas um indicador de status ("Chave detectada no ambiente" / "Variavel TDL_GEMINI_API_KEY ausente") e botao para abrir a pasta do `.env`.
> - **Opcao B:** Adicionar armazenamento criptografado local via Windows DPAPI (`CryptProtectData` via `ctypes`, zero dependencias extras) para permitir inserir a chave pela GUI sem texto claro em disco.

---

## Alteracoes Propostas

### 1. Extracao do Circuit Breaker Reutilizavel (`tradutor/tradutores/`)

#### [NEW] `tradutor/tradutores/disjuntor.py`
- Extrair a logica thread-safe de Circuit Breaker de `MotorTraducaoGoogle` para uma classe coesa `DisjuntorRede` (~95 linhas), reutilizavel por todos os provedores:
  - Lock de granularidade fina (`threading.Lock()`), nunca mantendo rede ou logging dentro da secao critica.
  - Sonda unica em Half-Open (`verificar() -> bool`), liberacao garantida em excecao imprevista (`liberar_sonda_interrompida()`), `registrar_sucesso()`, `registrar_falha()`.
  - Metodo auxiliar `calcular_atraso_backoff(tentativa: int) -> float` com backoff exponencial + jitter (`(2 ** tentativa) + random.uniform(0.0, 0.5)`).

#### [MODIFY] `tradutor/tradutores/base.py`
- Manter `ExcecaoDisjuntorAberto` e `ITradutor`.
- Adicionar `ExcecaoAutenticacaoProvedor(RuntimeError)` para erros permanentes `401`/`403` (que nao devem sofrer retentativa nem abrir erroneamente o disjuntor por rate-limit).
- Adicionar propriedade opcional `identificador_cache(self) -> str` em `ITradutor` (retornando `"google"` por padrao para compatibilidade retroativa).

---

### 2. Novo `MotorTraducaoGoogle` sobre `httpx` Moderno (`tradutor/tradutores/google.py`)

#### [MODIFY] `tradutor/tradutores/google.py`
- Remover `from googletrans import Translator`.
- Implementar `MotorTraducaoGoogle(ITradutor)` utilizando `httpx.Client` isolado por thread (`threading.local()`) com `timeout=httpx.Timeout(15.0, connect=5.0)`, `follow_redirects=True` e `DisjuntorRede` compartilhado na instancia:
  - Endpoint GTX (`https://translate.googleapis.com/translate_a/single`) com parametros `client=gtx`, `sl=src_lang`, `tl=dest_lang`, `dt=t`, `q=text` via `POST` form-urlencoded (evitando limites de tamanho de URL em lotes de ate 3500 caracteres).
  - Parser defensivo da estrutura JSON retornada (`"".join(parte[0] for parte in dados[0] if parte and parte[0])`), preservando quebras de linha `\n` internas do lote.
  - Tratamento diferenciado de status HTTP:
    - `429` / `5xx` / timeout -> retentativa com backoff + jitter ate `max_retries` e registro de falha no `DisjuntorRede`.
    - `400` / `401` / `403` -> falha permanente imediata sem retentativa.

---

### 3. Provedores Plugaveis e Fabrica (`tradutor/tradutores/`)

#### [NEW] `tradutor/tradutores/env_config.py`
- ~75 linhas: carregador leve de `.env` local (priorizando variaveis reais do sistema operacional sobre `.env`), validacao antecipada de variaveis obrigatorias por provedor e funcao `sanitizar_erro_http(texto)` que mascara qualquer ocorrencia de chave/token antes de logar (`perfil_caio §2`).

#### [NEW] `tradutor/tradutores/deepl.py`
- ~110 linhas: `MotorTraducaoDeepL(ITradutor)` sobre `httpx.Client` por thread + `DisjuntorRede`.
- Le `TDL_DEEPL_API_KEY` (detecta automaticamente endpoint Free `api-free.deepl.com` quando a chave termina com `:fx` ou Pro `api.deepl.com`).
- Mapeia codigos internos (`pt` -> `PT-BR`, `en` -> `EN-US`, `zh-cn` -> `ZH-HANS`, etc.).
- Nao retenta `401`/`403`/`456` (quota excedida).

#### [NEW] `tradutor/tradutores/gemini.py`
- ~130 linhas: `MotorTraducaoGemini(ITradutor)` sobre `httpx.Client` (REST `generativelanguage.googleapis.com/v1beta/models/{modelo}:generateContent`) + `DisjuntorRede`.
- Le `TDL_GEMINI_API_KEY` e `TDL_GEMINI_MODEL` (padrao configuravel, ex.: `gemini-2.5-flash`).
- Prompt de sistema estrito instruindo: traduzir linha por linha mantendo exatamente o mesmo numero de quebras `\n`, preservar integralmente tokens `TKGLOSS{n}T` e marcadores `\N`/`\n`, sem comentarios extras.

#### [NEW] `tradutor/tradutores/openai_compat.py`
- ~135 linhas: `MotorTraducaoOpenAICompat(ITradutor)` para endpoints `/v1/chat/completions` (Ollama `http://localhost:11434/v1`, LM Studio `http://localhost:1234/v1`, llamafile ou OpenAI).
- Le `TDL_LLM_BASE_URL`, `TDL_LLM_MODEL` e `TDL_LLM_API_KEY` (opcional para localhost; obrigatorio para hosts nao locais).
- Usa o mesmo contrato estrito de preservacao de contagem de linhas e tokens `TKGLOSS{n}T`.

#### [NEW] `tradutor/tradutores/fabrica.py`
- ~80 linhas: `FabricaTradutores.criar(provedor: str = "google", modelo: str = "", max_retries: int = 3) -> ITradutor` e `FabricaTradutores.listar_provedores_disponiveis()`.

#### [MODIFY] `tradutor/tradutores/__init__.py`
- Exportar `ITradutor`, `ExcecaoDisjuntorAberto`, `ExcecaoAutenticacaoProvedor`, `DisjuntorRede`, `MotorTraducaoGoogle`, `MotorTraducaoDeepL`, `MotorTraducaoGemini`, `MotorTraducaoOpenAICompat`, `FabricaTradutores`.

---

### 4. Integracao com Contratos, Cache, Orquestrador, CLI e UI

#### [MODIFY] `tradutor/contratos.py`
- Estender `ConfiguracaoPipeline` com campos opcionais e retrocompativeis:
  - `provedor_traducao: str = "google"`
  - `modelo_traducao: str = ""`

#### [MODIFY] `tradutor/cache.py` e `tradutor/servico_traducao.py`
- Adicionar parametro opcional `provedor: str = "google"` em `_gerar_hash`, `get`, `put`, `get_many` e `put_many`:
  - Quando `provedor in ("", "google")`, mantem exatamente `f"{src_lang}_{dest_lang}_{texto}"` (100% compativel com bancos SQLite existentes e Golden Master).
  - Quando `provedor` for outro (ex.: `"gemini:gemini-2.5-flash"`), gera `f"{provedor}_{src_lang}_{dest_lang}_{texto}"`.
- `ServicoTraducao` le `getattr(self._engine, "identificador_cache", "google")` e repassa ao cache.

#### [MODIFY] `tradutor/orquestrador.py` e `tradutor/cli.py`
- `OrquestradorTraducoes._process_files()` usa `FabricaTradutores.criar(...)` com base em `config.provedor_traducao` (ou preferencia de provedor quando `config is None`).
- `tradutor/cli.py`: adicionar flags `--provider` (`choices=["google", "deepl", "gemini", "openai_compat"]`, default `"google"`) e `--model` (opcional), mapeando `ExcecaoAutenticacaoProvedor` para um codigo de saida especifico em `CodigoSaidaCli`.

#### [MODIFY] `tradutor/ui/config/aba_geral.py` *(ou `modal_config.py`)* e `tradutor/locales/*.json`
- Adicionar seletor de motor de traducao e indicador somente-leitura de disponibilidade de credencial no ambiente (com chaves i18n sincronizadas nos 5 idiomas `pt-br`, `en`, `es`, `ja`, `zh-cn`).

---

### 5. Dependencias, Seguranca e Matriz CI

#### [MODIFY] `requirements.txt`
- Remover `googletrans==4.0.0-rc1`.
- Adicionar `httpx>=0.27.0,<1.0.0`.

#### [NEW] `.env.example` e [MODIFY] `.gitignore`
- Garantir `.env` no `.gitignore`.
- Versionar `.env.example` documentando sem valores reais:
  ```ini
  # Opcional: necessario apenas ao usar provedores alternativos ao Google padrao
  TDL_DEEPL_API_KEY=
  TDL_GEMINI_API_KEY=
  TDL_GEMINI_MODEL=gemini-2.5-flash
  TDL_LLM_BASE_URL=http://localhost:11434/v1
  TDL_LLM_MODEL=
  TDL_LLM_API_KEY=
  ```

#### [MODIFY] `.github/workflows/tests.yml`
- Ativar matriz de versoes Python: `python-version: ['3.11', '3.12', '3.13']`, comprovando compatibilidade real em Python 3.13+ sem `DeprecationWarning` do modulo `cgi`.

---

## Plano de Verificacao

### Testes Automatizados
1. **Novos testes unitarios (`tests/unit/test_provedores_traducao.py` e `test_disjuntor_google.py`):**
   - `DisjuntorRede`: concorrencia multithread, sonda Half-Open unica, liberacao em excecao inesperada e backoff com jitter.
   - `MotorTraducaoGoogle` (`httpx.MockTransport`): resposta valida multi-linha, resposta vazia, HTTP 429 com retry, HTTP 403 sem retry, isolamento de cliente por thread.
   - `MotorTraducaoDeepL`, `MotorTraducaoGemini`, `MotorTraducaoOpenAICompat` (todos com `httpx.MockTransport` 100% offline): traducao valida, erro `401`/`403` sem retry (`ExcecaoAutenticacaoProvedor`), validacao de chaves ausentes e garantia de que segredos nao aparecem em logs/excecoes.
   - `CacheTraducoes`: compatibilidade de hash legado para `"google"` e isolamento de chaves entre `"google"` e `"gemini"`.
   - `FabricaTradutores` e `cli.py --provider`.
2. **Suite completa em Python 3.11 e Python 3.13:**
   ```powershell
   .\venv\Scripts\pytest.exe tests\unit -v -W error::DeprecationWarning
   .\venv\Scripts\python.exe tests\e2e\test_srt_lote.py
   ```
   Criterio: 100% passed e **zero** `DeprecationWarning` de `cgi`.

### Verificacao Manual
1. Traduzir um arquivo `.srt` real curto usando o novo `MotorTraducaoGoogle` (`httpx`) para validar o parsing real do endpoint GTX em portugues.
2. Testar opcionalmente um endpoint local (ex.: Ollama) ou Gemini API via `.env` local e confirmar que `preferencias.json` nao recebe nenhuma chave de API e que os arquivos em `logs/` nao registram tokens.
3. Verificar no GitHub Actions que a matriz `3.11 / 3.12 / 3.13` fica verde antes de criar a tag `v2.11.0`.
