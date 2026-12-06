# Tradutor de Legendas

![GitHub Actions Workflow Status](https://img.shields.io/github/actions/workflow/status/CaioRosa96/TradutorDeLegendas/tests.yml?style=flat-square&label=Testes%20CI)
![Python](https://img.shields.io/badge/Python-3.11%2B-blue?style=flat-square)
![Licença](https://img.shields.io/badge/Licen%C3%A7a-MIT-green?style=flat-square)

O **Tradutor de Legendas** é uma ferramenta de automação para extração, transcrição opcional de áudio via IA local, tradução e multiplexação de legendas em arquivos de vídeo (`.mkv`, `.mp4`, `.webm`, `.avi` e `.wmv`), bem como legendas avulsas nos formatos SRT, ASS e TXT. O sistema emprega processamento assíncrono para garantir alto desempenho, acompanhado por tolerância a falhas, cache persistente local em dois níveis e proteção de contexto via glossário dinâmico.

---

## Uso Rápido (Instalador e Versão Portátil para Windows)

Se você deseja utilizar o aplicativo sem instalar Python ou configurar ambiente de desenvolvimento:

1. Acesse a página de [**Releases**](https://github.com/CaioRosa96/TradutorDeLegendas/releases/latest) e escolha uma das opções:
   - **Instalador Windows (Recomendado):** baixe e execute **`TradutorLegendas-v*-Setup.exe`** (instala por usuário em `%LocalAppData%\Programs\TradutorLegendas`, sem exigir privilégios de administrador, preservando `.env`, `preferencias.json`, `cache_traducoes.db*`, `glossarios/` e `bin/` em atualizações).
   - **Versão Portátil (`--onedir`):** baixe e extraia **`TradutorLegendas-v*-win64.zip`** (ou `TradutorLegendas_Classico-v*-win64.zip`) em uma pasta com permissão de escrita e execute `TradutorLegendas.exe`.
2. Arraste seus vídeos (`.mkv`, `.mp4`, `.webm`, `.avi`, `.wmv`) ou legendas (`.srt`, `.ass`, `.txt`) para a janela, escolha o idioma de destino e clique em **Iniciar Tradução**.

> [!WARNING]
> **Aviso do Windows SmartScreen ("O Windows protegeu o computador"):**
> Como este é um projeto independente de código aberto e o executável não possui um certificado comercial pago (EV Code Signing), o Windows pode exibir um alerta na primeira execução.
> Para prosseguir normalmente, clique em **Mais informações** e, em seguida, no botão **Executar assim mesmo**. Você também pode validar a integridade do binário conferindo o hash no arquivo `SHA256SUMS.txt` anexado à Release ou executar diretamente a partir do código-fonte via `iniciar.bat`.

---

## Funcionalidades Principais

- **Tradução em Lote Concorrente:** Utiliza `asyncio` e `ThreadPoolExecutor` com isolamento de cliente por thread (`threading.local`) para particionar e traduzir legendas em paralelo, respeitando a cadência da API.
- **Cache Local Inteligente em Dois Níveis (SQLite WAL):** Sistema `CacheTraducoes` que armazena assinaturas SHA-256 tanto de blocos inteiros quanto de linhas individuais (`get` e `get_many` fatiado). Reaproveita instantaneamente falas repetidas (como aberturas e encerramentos entre episódios) mesmo quando o restante do bloco muda.
- **Escudo Anti-Alucinação (Tokenização Isolada):** Substitui nomes próprios, siglas com pontuação e tags de formatação ASS/HTML por tokens protegidos antes do envio ao motor de tradução e restaura os valores originais após a resposta.
- **Dicionários Específicos e Integração AniList:** Suporta glossários customizados por obra na pasta `glossarios/` e extração automática de personagens via GraphQL (`auto_alimentar`).
- **Transcrição Opcional de Áudio com Diagnóstico Acústico (Mozilla Whisperfile):** Vídeos que não possuem legendas embutidas podem ter o áudio extraído, filtrado na faixa de voz humana (WAV PCM 16 kHz mono) e transcrito localmente para `.srt` antes de seguir para a tradução. Inclui recomendador automático de modelo (`RecomendadorModeloWhisper`) baseado em duração, acústica e RAM livre, além de catálogo com download sob demanda (`tiny`, `small`, `medium` e `large-v3`).
- **Suporte Multi-Contêiner de Vídeo (`.mkv`, `.mp4`, `.webm`, `.avi`, `.wmv`):** Extrai trilhas de legenda ou áudio via MKVToolNix e FFmpeg, traduz preservando estilizações e permite escolher entre converter sem perda de qualidade (`stream copy`) para `.mkv` (preservando estilos `.ass`) ou manter o formato original do arquivo (`mov_text` para MP4, `webvtt` para WebM ou `.srt` externo para AVI/WMV).
- **Detecção e Mapeamento Localizado de Idiomas:** Varre faixas disponíveis em contêineres de vídeo e mapeia códigos ISO-639-2 para códigos ISO-639-1 com abreviações nativas localizadas nos 5 idiomas da interface (`pt-br`, `en`, `es`, `ja`, `zh-cn`).

---

## Tolerância a Falhas e Resiliência

- **Circuit Breaker (Disjuntor de Rede Compartilhado):** O motor de tradução monitora falhas consecutivas da API sob lock de granularidade fina e compartilha o estado do disjuntor ao longo de toda a fila de arquivos no `OrquestradorTraducoes`.
- **Fallback Sequencial Resiliente:** Se a tradução em lote apresentar discrepância na contagem de linhas retornadas, o sistema comuta automaticamente para tradução individual item a item com consulta ao cache.
- **Auditoria Estruturada de Logs com Rotação e Teto de Disco:** Toda a operação do sistema é gravada em arquivos diários na pasta `logs/` (com fallback automático para `%LOCALAPPDATA%` quando executado em diretórios protegidos), retenção automática dos últimos 7 dias, teto de 20 MB por arquivo diário, cabeçalho de diagnóstico real do Windows 10/11 e captura global de exceções não tratadas (`sys.excepthook` / `threading.excepthook`).

---

## Arquitetura (Padrão MVC, Strategy e Ports)

O projeto é estruturado segundo os princípios de separação de responsabilidades (MVC e Design Patterns):

- **View (`tradutor/interface.py` e `tradutor/ui/`):** Interface gráfica inspirada no layout moderno do LosslessCut (painel lateral de parâmetros, fila em grade tabular densa de 30px por arquivo, seletor de 4 temas com conformidade WCAG, modal de configurações e console de logs retrátil). A versão clássica permanece preservada em `tradutor/interface_classica.py`.
- **Controller (`tradutor/controlador.py`):** Camada mediadora que processa comandos do usuário e sincroniza eventos entre a interface e as regras de negócio.
- **Model / Orquestrador (`tradutor/orquestrador.py`):** Gerenciador de pipeline que coordena o fluxo em lote de forma desacoplada da interface gráfica.
- **Estratégias (`tradutor/estrategias/`):** Aplicação do Strategy e Template Method via `FabricaProcessadores`, delegando a lógica especializada para `ProcessadorMkv` ou `ProcessadorSrt`.
- **Serviço de Tradução (`tradutor/servico_traducao.py` e `tradutor/tradutores/`):** Motor assíncrono que abstrai provedores plugáveis através da interface `ITradutor` (`MotorTraducaoGoogle` sobre `httpx` moderno como padrão gratuito, além de adaptadores opcionais para DeepL, Gemini e endpoints compatíveis com OpenAI via variáveis de ambiente/`.env`).
- **Transcritores (`tradutor/transcritores/`):** Módulo opt-in desacoplado sob o contrato `ITranscritor` com implementação `MotorWhisperfile` e diagnóstico acústico/hardware em `RecomendadorModeloWhisper`.
- **Manipulação de Mídia (`tradutor/manipulador_midia.py`):** Porta `ManipuladorMidiaPort` desacoplada com adaptadores para `mkvmerge`, `mkvextract` e `ffmpeg`.
- **Interface de Linha de Comando Headless (`tradutor/cli.py` e `tradutor/diagnostico_sistema.py`):** Execução sem GUI via `--headless` e autodiagnóstico de ambiente via `--check` (validando MKVToolNix, FFmpeg, GPU/VRAM, permissões e schema SQLite sem exigir `--input`), com saídas em JSON (`--json` / `--json-output`), controle de transcrição (`--force-whisper`, `--enable-whisper`) e códigos de saída padronizados.
- **Tradução de Textos Extensos (`tradutor/servico_textos_extensos.py`):** Particionamento hierárquico com orçamento dinâmico de caracteres e recomposição determinística.

---

## Instalação e Execução

### Pré-requisitos
- Python 3.11 a 3.13+ (caso execute pelo código-fonte; matriz testada no CI em Python 3.11, 3.12 e 3.13).
- *(Opcional para motores alternativos)* Crie um arquivo `.env` a partir de [`.env.example`](.env.example) caso deseje usar DeepL, Gemini ou OpenAI/Ollama/LM Studio; o motor padrão Google Translate funciona sem chaves.
- MKVToolNix e FFmpeg (necessários apenas para processamento de contêineres de vídeo; legendas `.srt`/`.ass`/`.txt` avulsas não exigem ferramentas externas):
  - **Opção 1 (Assistente Integrado na Interface):** Caso os binários não sejam encontrados na pasta local (`mkvtoolnix/` ou `bin/`) nem na pasta padrão (`C:\Program Files\MKVToolNix`), o aplicativo exibe automaticamente uma janela de escolha permitindo **baixá-los sob demanda** ou **selecionar outra pasta** do computador onde já estejam instalados.
  - **Opção 2 (Script `iniciar.bat`):** Detecta a instalação padrão no sistema ou instala automaticamente via `winget`.
- *(Opcional)* Mozilla Whisperfile para transcrição de vídeos sem legenda:
  - O próprio aplicativo oferece catálogo integrado nas Configurações e no modal de confirmação para baixar sob demanda os modelos `tiny`, `small`, `medium` ou `large-v3` diretamente para a pasta `bin/`.

### Execução Rápida (Windows)
Dê um duplo clique no arquivo **`iniciar.bat`**. O script configura automaticamente o ambiente virtual (`venv/`), valida as dependências com verificação SSL e inicia a aplicação.

### Execução Manual
```bash
# Clone o repositório
git clone https://github.com/CaioRosa96/TradutorDeLegendas.git

# Crie e ative o ambiente virtual
python -m venv venv
.\venv\Scripts\activate

# Instale as dependências
pip install -r requirements.txt

# Inicie a aplicação
python TradutorLegendas26.py
```

---

## Suíte de Testes e Qualidade

O repositório possui cobertura de **441 testes unitários automatizados** com pytest, além de integração contínua (CI) em matriz Python 3.11–3.13 e publicação automatizada de Releases (`--onedir` + Inno Setup 6 + `SHA256SUMS.txt` multi-artefato) via GitHub Actions.

### Testes Unitários
Os testes rodam de forma 100% offline, utilizando diretórios temporários e injeção de mocks:
```bash
pytest tests/unit/ -v
```
Você também pode rodar os testes diretamente pelo script auxiliar **`testar.bat`**.

**Cobertura dos testes:**
- `test_contratos_escudo.py`: Imutabilidade de Value Objects (`LinhaProtegida`, `ConfiguracaoPipeline`), porta `InteracaoUsuarioPort` e Golden Master SHA-256.
- `test_glossario.py` e `test_glossario_port.py`: Tokenização reversível em regex combinada única, preservação de tags ASS/HTML, siglas com pontuação (`U.A.`) e porta `BuscadorEntidadesPort`.
- `test_disjuntor_google.py`: Concorrência do Circuit Breaker, sonda Half-Open segura, jitter no backoff e isolamento `threading.local`.
- `test_cache.py`: Operações SQLite WAL sob concorrência de 20 threads, `get_many` fatiado e `put_many` atômico.
- `test_servico_traducao.py`: Simulação assíncrona da API, cache em dois níveis e fallback sequencial.
- `test_servico_textos_extensos.py`: Particionamento hierárquico com orçamento de caracteres, fallback recursivo e persistência em lote via `put_many`.
- `test_transcritor_whisper.py` e `test_repositorio_whisper.py`: Resolução de binário Whisperfile, catálogo de modelos com download atômico, conversão FFmpeg WAV 16 kHz e fallback MKV.
- `test_manipulador_midia.py`: Contrato hexagonal `ManipuladorMidiaPort`, adaptador `AdaptadorMkvToolNixFFmpeg` e `FakeManipuladorMidia` determinístico.
- `test_cli.py`: Interface de linha de comando headless (`--headless`), saída JSON (`--json`), `--force-whisper` sem mutação em disco e códigos de saída.
- `test_alimentar_glossario.py`: Sanitização de nomes de arquivo e integração mockada com a API AniList.
- `test_tema.py`, `test_config_e_modais.py` e `test_gerenciador_fila.py`: Contraste matemático WCAG 2.x nos 4 temas, contrato de paridade de chaves e placeholders `{n}` nos 5 idiomas de i18n, modais e fila pura desacoplada da UI.
- `test_logger_atualizador_som.py`: Logger resiliente (retenção de 7 dias, teto de 20 MB e fallback `%LOCALAPPDATA%`), verificador semântico de atualizações (`VerificadorAtualizacao`) e síntese de áudio WAV PCM em memória (`gerar_wav_acorde_conclusao`).
- `test_instalador_dependencias.py`: Prioridade de pasta customizada do usuário fora das pastas padrão, validação de diretórios, instalação sob demanda via `winget` e solicitação contextual do MKVToolNix.
- `test_idiomas.py`: Conversão bidirecional entre códigos ISO-639-2 e códigos do Google Translate.
- `test_versao.py` e `test_ponto_entrada.py`: Contrato SSOT de versão (`InfoVersao`) e ordem de inicialização dos pontos de entrada.
- `test_refatoracao_v210.py`: Helpers decompostos de `ServicoTraducao`, funções puras de `cli.py`, submódulos de `tradutor/midia/` e alvo `--alvo cli` em `packaging/build.py`.
- `test_provedores_traducao.py`: `DisjuntorRede`, leitura/sanitização de `.env`, adaptadores offline (`Google`, `DeepL`, `Gemini`, `OpenAI-compat`) via `httpx.MockTransport`, `FabricaTradutores`, isolamento de cache por provedor e flags `--provider`/`--model` na CLI.
- `test_presenters_ui.py` e `test_arquitetura_ast.py`: Presenters Zero-GUI (`DependenciasPresenter`, `TemaPresenter`, `GrimorioPresenter`, `WhisperGpuPresenter`) e Fitness Functions AST proibindo `subprocess` na UI e toolkits gráficos no núcleo/presenters.
- `test_packaging_inno.py` e `test_atualizador_onedir.py`: Empacotamento `--onedir` com `LICENSES/`, Inno Setup 6 (`PrivilegesRequired=lowest`), `SHA256SUMS.txt` multi-artefato e auto-update `SHA-256` com backup `.bak`, rollback automático e preservação de dados do usuário.
- `test_boost_regressoes.py`: Suíte consolidada de regressões de concorrência, contratos imutáveis, cancelamento, CLI headless e integridade do pipeline.

### Teste E2E (End-to-End)
Validação de pipelines completos de lote em ambiente controlado:
```bash
python tests/e2e/test_srt_lote.py
```

---

## Licença e Avisos de Terceiros

- **Código-Fonte do Projeto:** Licenciado sob os termos da **Licença MIT**. Consulte o arquivo [LICENSE](LICENSE) para o texto integral.
- **Ferramentas Externas e Componentes de Terceiros:**
  - **MKVToolNix (`mkvmerge` / `mkvextract`):** Licenciado sob **GPLv2** (Copyright Moritz Bunkus). Por conformidade estrita com a licença **MIT** deste repositório, os executáveis distribuídos nas Releases **não embutem binários GPLv2**: o aplicativo invoca a instalação já presente no computador do usuário (na pasta local, pasta padrão ou pasta customizada) ou oferece o download sob demanda mediante confirmação explícita. Código-fonte oficial do MKVToolNix em https://mkvtoolnix.download/source.html e https://gitlab.com/mbunkus/mkvtoolnix.
  - **Mozilla Whisperfile / Llamafile:** Baixado sob demanda diretamente da Mozilla no Hugging Face, licenciado sob **Apache 2.0** (Llamafile) e **MIT** (`whisper.cpp` / OpenAI Whisper).
  - Para a relação completa de avisos legais, licenças e links de código-fonte de terceiros, consulte o arquivo [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
