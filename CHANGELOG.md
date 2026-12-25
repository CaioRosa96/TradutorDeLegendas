# Histórico de Versões (Changelog)

Todas as mudanças relevantes deste projeto são documentadas neste arquivo, seguindo o padrão [Keep a Changelog](https://keepachangelog.com/pt-BR/1.0.0/) e o esquema de versionamento semântico.

---

## [3.0.1] - 2026-12-25

### Corrigido
- **Auto-update no diálogo inicial (`MainWindow.PerguntarAtualizacao`):** ao confirmar a atualização automática exibida na inicialização do aplicativo, o TDL agora baixa, valida o hash `SHA-256`, dispara o script de substituição e reinicia automaticamente (com progresso inline no rodapé), recorrendo ao navegador apenas quando não há permissão/suporte local ou em caso de falha registrada em log.
- **Propagação do diretório da aplicação (`ControladorApp`):** a verificação em segundo plano ao iniciar agora informa `diretorioApp` ao `VerificadorAtualizacao`, garantindo a detecção correta de `PodeAutoAtualizar` em instalações locais.
- **Resiliência do download e substituição (`AplicadorAtualizacaoDiretorio` e `AbaSobreView`):** unificado o fluxo de execução via `VerificadorAtualizacao.ExecutarOuAbrirNavegadorAsync`, exibindo progresso percentual inline, registrando falhas em `LoggerRotativo.Error`, ampliando o timeout de download de 30 segundos para 5 minutos e adicionando backup/rollback de `e_sqlite3.dll` e `LICENSES` no script `.cmd` de substituição.

### Adicionado
- **Testes de regressão para auto-update (`PresentationZeroGuiTests`):** 4 novos testes cobrindo backup/rollback de `e_sqlite3.dll` e `LICENSES` no script `.cmd`, execução *in-place* sem abrir o navegador, fallback com registro de erro em falha de rede e propagação de `diretorioApp` pelo `ControladorApp` (totalizando 99 testes automatizados).

---

## [3.0.0] - 2026-12-25

### Adicionado
- **Migração integral (Strangler Fig) para C# 13 / .NET 9:** nova solução `TradutorLegendas.sln` com 8 projetos em `src/` (`Tdl.Domain`, `Tdl.Application`, `Tdl.Adapters.Persistence`, `Tdl.Adapters.Translation`, `Tdl.Adapters.Media`, `Tdl.Presentation`, `Tdl.Cli`, `Tdl.Desktop`) e 3 projetos de testes + `GoldenData` em `tests/`, compilando sob `-warnaserror` com `0` avisos.
- **Interface Desktop em Avalonia UI 11.2.5 (`TradutorLegendas.exe` Single-File Self-Contained):** layout moderno utilitário com grade tabular densa, 4 temas com conformidade WCAG, 5 idiomas (`pt-br`, `en`, `es`, `ja`, `zh-cn`, 173 chaves), modais desacoplados com Presenters Zero-GUI, síntese de áudio WAV em memória (`SintetizadorSomWav`) e delegação fast-path transparente para a CLI quando acionado com flags de terminal (`--headless`, `--check`, `--feed-glossary`, `--input`).
- **Executável Headless Native AOT (`TradutorLegendas.Cli.exe`):** compilação nativa sem reflexão dinâmica (`TdlCliJsonContext`), com paridade integral ao contrato de integração do Omnime / Batuta (`v1.9.0`), suportando `--headless`, `--check --json` (`schema_version == 1`), `--feed-glossary`, `--provider`, `--model`, `--whisper-device` e códigos de saída padronizados.
- **Isolamento de subprocessos via Windows Job Objects (`WindowsJobObjectGuard`):** garante o encerramento automático e determinístico de processos filhos externos (`mkvmerge`, `mkvextract`, `ffmpeg`, `whisper-cli`) em cancelamentos ou término inesperado.
- **Detecção nativa multi-fabricante de GPU/VRAM via DXGI/Vulkan sem WMI (`DxgiGpuProbe` e `DetectorHardwareGpu`):** consulta direta de VRAM dedicada 64-bit e disponibilidade Vulkan sem dependência de WMI nem limite de 4 GB.
- **Codecs nativos de legendas (`AssSsaSubtitleCodec`, `SrtSubtitleCodec`, `TmpSubtitleCodec`, `MicroDvdAndMpl2Codecs`):** parsing e serialização nativos validados bit-a-bit por *Golden Tests* com paridade 1:1 em relação ao `pysubs2`.
- **Suíte de 95 testes automatizados `.NET 9` (`xUnit` + `Avalonia.Headless.XUnit`):** inclui *Golden Tests* de escudo de glossário (`TKGLOSS{n}T`), hashes de cache SQLite, contratos CLI JSON e codecs de legenda.
- **Empacotamento em PowerShell puro (`packaging/build.ps1` e `packaging/generate-release-notes.ps1`):** publica `TradutorLegendas.exe` (Single-File), `TradutorLegendas.Cli.exe` (Native AOT), pacote portátil `TradutorLegendas-v*-win64.zip`, instalador Inno Setup 6 (`TradutorLegendas-v*-Setup.exe`, `PrivilegesRequired=lowest`) e manifesto `SHA256SUMS.txt` multi-artefato com auditoria GPLv2 automatizada.

### Modificado
- **Preservação 100% *in-place* e Auto-Update `SHA-256` (`AplicadorAtualizacaoDiretorio`):** mantém integralmente `.env`, `preferencias.json`, `cache_traducoes.db*` (`PRAGMA user_version = 1` e hashes SHA-256 retrocompatíveis com a série `v2.x`), `glossario.txt`, `glossarios/` e `bin/` em atualizações, executando backup `.bak`, rollback automático em caso de falha e limpeza automática da pasta legada `_internal/` de instalações PyInstaller anteriores.
- **Pipelines CI/CD exclusivos para `.NET 9` (`.github/workflows/tests.yml` e `.github/workflows/release.yml`):** removidos os jobs Python (`ruff`, `mypy`, `pytest`, PyInstaller) e consolidados build `-warnaserror`, testes xUnit, publicação Native AOT, smoke test `--check --json` e auditoria de release em PowerShell puro (mantendo intacta a compilação do runtime Vulkan em `runtime-gpu.yml`).
- **Conformidade legal e i18n:** atualizados [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md), `LICENSES/THIRD_PARTY_NOTICES.txt` e a chave `lbl_licenca` nos 5 locales para refletir `.NET 9`, `Avalonia UI`, `Microsoft.Data.Sqlite` e `SQLitePCLRaw`, preservando integralmente a política de Mera Agregação GPLv2/LGPL para `MKVToolNix`, `FFmpeg` e `Mozilla Whisperfile`.
- **Fonte única da verdade de versão (`InfoVersao.Numero`):** atualizada para `"3.0.0"` em `src/Tdl.Domain/Versioning/InfoVersao.cs` e `Directory.Build.props`.

### Removido
- **Arquivamento do legado Python (`v2.14.0`):** removidos da árvore ativa os módulos `tradutor/`, entrypoints `TradutorLegendas26.py`, `TradutorLegendas26_Classico.py`, `alimentar_glossario.py`, metadados Python (`pyproject.toml`, `requirements*.txt`), scripts PyInstaller (`packaging/*.py`, `packaging/*.spec`), suítes `pytest` legadas e scripts `.bat` da era Python.
- **Descontinuação da edição Clássica (`TradutorLegendas_Classico`):** consolidada a experiência em um único executável moderno em Avalonia UI (`TradutorLegendas.exe`) acompanhado pela CLI Native AOT (`TradutorLegendas.Cli.exe`).

---

## [2.14.0] - 2026-12-06

### Adicionado
- Presenters puros Zero-GUI (`tradutor/ui/dependencias_presenter.py`, `tradutor/ui/tema_presenter.py` e `tradutor/ui/grimorio_presenter.py`) desacoplando máquina de estados, ordenação/validação de temas e indexação/filtragem de glossários de `tkinter`/`customtkinter`, cobertos em `tests/unit/test_presenters_ui.py` e protegidos por Fitness Functions AST em `tests/unit/test_arquitetura_ast.py`.
- Versionamento formal de esquema SQLite (`SCHEMA_VERSION = 1` via `PRAGMA user_version`) em `tradutor/cache.py` com migração automática in-place de bancos legados (`user_version = 0`) e suporte à variável `TRADUTOR_CACHE_DB`.
- Diagnóstico estruturado `--check` em `tradutor/cli.py` e `tradutor/diagnostico_sistema.py` (também roteado diretamente por `TradutorLegendas26.py --check` sem importar toolkits gráficos), validando MKVToolNix, FFmpeg, GPU/VRAM, permissões reais de escrita e integridade do cache SQLite WAL sem exigir `--input`.
- Infraestrutura de distribuição `--onedir` e instalador Windows em `packaging/inno_installer.py`, `packaging/tradutor_setup.iss` (`PrivilegesRequired=lowest` em `%LocalAppData%\Programs\TradutorLegendas`), `packaging/release_notes.py` e pasta `LICENSES/`.
- Auto-update seguro para distribuições `--onedir` em `tradutor/aplicador_atualizacao.py` e `tradutor/atualizador.py`, com validação estrita de URLs HTTPS do GitHub, verificação `SHA-256` em tempo constante via `SHA256SUMS.txt` ou `asset.digest`, bloqueio contra *ZipSlip*, substituição transacional com backup `.bak`, rollback automático em falhas e preservação integral de `.env`, `preferencias.json`, `cache_traducoes.db*`, `glossario.txt`, `glossarios/` e `bin/`.
- Suítes unitárias offline `tests/unit/test_packaging_inno.py` e `tests/unit/test_atualizador_onedir.py`.

### Modificado
- Refatorados `tradutor/ui/modal_dependencias.py`, `tradutor/ui/modal_tema.py` e `tradutor/ui/modal_grimorio.py` para delegar estado, validação e formatação aos novos presenters puros.
- Evoluídos `packaging/build.py` e `.github/workflows/release.yml` para compilar e publicar pacotes portáteis `--onedir` (`TradutorLegendas-v*-win64.zip` e `TradutorLegendas_Classico-v*-win64.zip` com `LICENSES/` e `bin/LEIA-ME.txt`), instalador Inno Setup 6 (`TradutorLegendas-v*-Setup.exe`), runtime GPU Vulkan (`whisper-vulkan-win-x64.zip`) e manifesto `SHA256SUMS.txt` multi-artefato verificado em CI.
- Atualizado `.github/workflows/tests.yml` para incluir os novos presenters puros no gate de cobertura do núcleo não-GUI.
- Atualizada a versão centralizada em `InfoVersao.NUMERO` para `"2.14.0"`.

---

## [2.13.0] - 2026-12-06

### Adicionado
- Arquivo `pyproject.toml` na raiz centralizando configurações de `ruff` (`target-version = "py311"`, regras `E, F, W, B, I, UP017, UP015, UP012, UP045, UP035, C901` com `max-complexity = 12`), `mypy` gradual (`check_untyped_defs`, `warn_unused_ignores`, `no_implicit_optional`), `coverage` (`source = ["tradutor"]`, `branch = true`), `pytest` e `[project.optional-dependencies].dev`.
- Arquivo `requirements-dev.txt` separando ferramentas de testes, qualidade estática e empacotamento (`pytest`, `pytest-asyncio`, `pytest-mock`, `pytest-cov`, `ruff`, `mypy`, `pyinstaller`), mantendo `requirements.txt` enxuto para runtime.
- Exportação de `__version__` a partir de `InfoVersao.NUMERO` em `tradutor/__init__.py`.
- Método de infraestrutura `GerenciadorConfig.abrir_pasta_no_sistema` (`tradutor/config.py`) encapsulando abertura de diretórios no sistema operacional (`os.startfile` com fallback `explorer` / `open` / `xdg-open`).
- Suíte de Fitness Functions AST em `tests/unit/test_arquitetura_ast.py` validando via AST as 5 portas `@runtime_checkable` (`EscudoTagsPort`, `CacheTraducaoPort`, `InteracaoUsuarioPort`, `BuscadorEntidadesPort`, `ManipuladorMidiaPort`), proibindo `subprocess` em `tradutor/ui/` e proibindo imports de `tkinter`/`customtkinter`/`tkinterdnd2` nas camadas de núcleo, motores e presenters puros.

### Modificado
- Removida a chamada direta a `subprocess.Popen(["explorer", ...])` de `tradutor/ui/modal_grimorio.py`, delegando para `GerenciadorConfig.abrir_pasta_no_sistema`.
- Decompostos os 11 hotspots de complexidade ciclomática (`C901 > 12`) em `tradutor/cli.py`, `tradutor/estrategias/processador_base.py`, `tradutor/glossario.py`, `tradutor/particionador_texto.py`, `tradutor/tradutores/deepl.py`, `tradutor/tradutores/openai_compat.py`, `tradutor/transcritores/repositorio_modelos.py`, `tradutor/transcritores/whisperfile.py`, `tradutor/ui/modal_whisper.py`, `tradutor/ui/painel_gpu_whisper.py` e `tests/e2e/test_srt_lote.py`.
- Zerados 100% dos apontamentos de `ruff check tradutor tests packaging` (incluindo `B904`, `B905`, `B023`, `B007`, `E741`, `F841`) e de `mypy tradutor` (incluindo correções de contrato em `tradutor/ui/tema.py`, `tradutor/servico_traducao.py`, `tradutor/transcritores/fabrica.py`, `tradutor/ui/gerenciador_fila.py`, `tradutor/ui/sincronizador_thread.py`, `tradutor/cache.py`, `tradutor/interface.py`, `tradutor/interface_classica.py` e motores `httpx`).
- Atualizados `.github/workflows/tests.yml` (exigindo `ruff check`, `mypy tradutor`, `pytest tests/unit -v --cov=tradutor --cov-branch` e gate de cobertura do núcleo não-GUI `>= 80%` linhas e `>= 65%` branches) e `.github/workflows/release.yml` (instalando `requirements-dev.txt`).
- Atualizada a versão centralizada em `InfoVersao.NUMERO` para `"2.13.0"`.

---

## [2.12.0] - 2026-12-03

### Adicionado
- Detecção multi-fabricante de GPU (NVIDIA, AMD e Intel) em `tradutor/transcritores/hardware_gpu.py` (`DetectorHardwareGPU` e `InfoGPU`), combinando checagem de `vulkan-1.dll`, `nvidia-smi` (VRAM livre real e `compute_cap`) e leitura 64-bit `HardwareInformation.qwMemorySize` via `winreg` (sem limite de 4 GB do WMI), com tabela calibrada de offload completo (`tiny: 380 MB`, `small: 900 MB`, `medium: 2100 MB`, `large-v3: 3800 MB`).
- Gerenciador seguro de runtime GPU em `tradutor/transcritores/repositorio_runtime_gpu.py` (`RepositorioRuntimeGpu`) para download sob demanda do pacote Vulkan (`whisper-vulkan-win-x64.zip`) com streaming via `httpx`, validação obrigatória `SHA-256`, proteção contra *Zip Slip* e detecção opcional de CUDA manual em `bin/gpu-cuda/`.
- Extração local em streaming de pesos `ggml-*.bin` a partir da raiz dos executáveis `.llamafile` em `RepositorioModelosWhisper.garantir_arquivo_modelo_ggml`.
- Motor `MotorWhisperCpp` (`tradutor/transcritores/whisper_cpp.py`), `TranscritorResiliente` e `FabricaTranscritores` (`tradutor/transcritores/fabrica.py`) com fallback automático para CPU (`MotorWhisperfile`) em falhas de runtime gráfico/VRAM.
- Flags `--whisper-device` (`auto|gpu|cpu`) e `--download-gpu-runtime` em `tradutor/cli.py`, além dos campos `aceleracao_whisper` e `baixar_runtime_gpu` em `ConfiguracaoPipeline` e `PreferenciasUsuario`.
- Presenter puro sem Tkinter (`tradutor/ui/whisper_gpu_presenter.py`) e subpainel `PainelGpuWhisper` (`tradutor/ui/painel_gpu_whisper.py`) integrados ao `ModalConfirmacaoWhisper` e `AbaGeralConfig`, com paridade completa nos 5 idiomas (`tradutor/locales/*.json`).
- Workflow de CI reproduzível `.github/workflows/runtime-gpu.yml` para compilar `whisper-cli.exe` + `ggml-vulkan.dll` (`-DGGML_VULKAN=ON`) e integração na esteira de release (`.github/workflows/release.yml`).
- Novas suítes unitárias offline: `tests/unit/test_hardware_gpu.py`, `tests/unit/test_repositorio_runtime_gpu.py`, `tests/unit/test_transcritor_whisper_cpp.py` e `tests/unit/test_whisper_gpu_presenter.py`.

### Modificado
- Atualizado `RecomendadorModeloWhisper` para incluir telemetria GPU/VRAM no diagnóstico e ajustar recomendações `medium -> small` quando a VRAM livre só comportar `small` em offload completo.
- Atualizado `ProcessadorMkv._transcrever_audio_mkv` para instanciar o motor via `FabricaTranscritores.criar`.
- Atualizada a versão centralizada em `InfoVersao.NUMERO` para `"2.12.0"`.

---

## [2.11.0] - 2026-12-03

### Adicionado
- Arquitetura multi-provedor plugável sobre `ITradutor` em `tradutor/tradutores/` com `DisjuntorRede` (`disjuntor.py`), leitura segura de ambiente (`env_config.py`), `FabricaTradutores` (`fabrica.py`) e motores `MotorTraducaoDeepL` (`deepl.py`), `MotorTraducaoGemini` (`gemini.py`) e `MotorTraducaoOpenAICompat` (`openai_compat.py`) sobre `httpx` puro.
- Arquivo `.env.example` documentando variáveis opcionais (`TDL_DEEPL_API_KEY`, `TDL_GEMINI_API_KEY`, `TDL_GEMINI_MODEL`, `TDL_LLM_BASE_URL`, `TDL_LLM_MODEL`, `TDL_LLM_API_KEY`) e regras no `.gitignore` para `.env` e `.env.local`.
- Suporte a `--provider`, `--model` e código de saída `6` (`ERRO_AUTENTICACAO`) em `tradutor/cli.py`, além dos campos `provedor_traducao` e `modelo_traducao` em `ConfiguracaoPipeline` e `PreferenciasUsuario`.
- Seletor de motor de tradução e indicador somente-leitura de disponibilidade de credencial no ambiente em `AbaGeralConfig` (`tradutor/ui/config/aba_geral.py`), com paridade de chaves nos 5 idiomas (`locales/*.json`).
- Matriz Python `3.11`, `3.12` e `3.13` no workflow de CI (`.github/workflows/tests.yml`).
- Suíte de testes unitários offline em `tests/unit/test_provedores_traducao.py` com `httpx.MockTransport` cobrindo os 4 motores, sanitização de segredos, fábrica, cache por provedor e CLI.

### Modificado
- Substituído `googletrans==4.0.0-rc1` (dependente de `httpx==0.13.3` e do módulo removido `cgi`) por `httpx>=0.27.0,<1.0.0` em `requirements.txt` e no novo `MotorTraducaoGoogle`.
- Particionamento de chave no `CacheTraducoes` por provedor/modelo preservando 100% do hash SHA-256 legado para `"google"`.
- Atualizados `OrquestradorTraducoes` e `ProcessadorArquivoBase` para instanciar motores via `FabricaTradutores` e interromper filas em `ExcecaoAutenticacaoProvedor`.

---

## [2.10.0] - 2026-12-03

### Adicionado
- Pacote modular `tradutor/midia/` (`inspecao.py`, `extracao.py`, `multiplexacao.py`) isolando responsabilidades de contêineres MKV/MP4/WebM por baixo da fachada `ManipuladorMkv`.
- Pacote modular `tradutor/ui/config/` (`componentes.py`, `aba_geral.py`, `aba_sistema.py`, `aba_sobre.py`) separando a fábrica DRY de widgets e cada aba de `ModalConfiguracoes`.
- Alvo opcional `--alvo cli` em `packaging/build.py` para gerar `TradutorLegendas_CLI.exe` em modo `--console` sob demanda, mantendo `TradutorLegendas.exe` e `TradutorLegendas_Classico.exe` no alvo padrão `todos`.
- Índice central [docs/INDICE.md](docs/INDICE.md) e arquivamento de 12 planos históricos concluídos em `docs/historico/`.
- Suíte de testes unitários focada na refatoração estrutural em `tests/unit/test_refatoracao_v210.py` e validação modular de abas em `tests/unit/test_config_e_modais.py`.

### Modificado
- Decomposto `ServicoTraducao._traduzir_lote` em métodos coesos (`_eh_erro_disjuntor`, `_preparar_textos_lote`, `_normalizar_linhas_traduzidas`, `_avancar_progresso`, `_restaurar_originais`, `_tentar_cache_nivel2`, `_traduzir_sublote_pendente`, `_executar_fallback_pendentes`, `_executar_fallback_sequencial`).
- Modularizado `executar_cli` em `tradutor/cli.py` com funções puras testáveis (`_criar_resultado`, `_validar_entrada`, `_validar_precondicoes_video`, `_enriquecer_glossario_cli`, `_executar_pipeline_cli`).
- Convertidos `tradutor/ui/modal_config.py` e `tradutor/manipulador_mkv.py` em fachadas finas mantendo 100% da API pública e compatibilidade de testes.

---

## [2.9.4] - 2026-11-28

### Adicionado
- Testes unitários e de regressão cobrindo mapeamento relativo `-map 0:s:<indice>` e fallback em contêineres não-MKV no `ManipuladorMkv`, fluxo completo MKV integrado ao `OrquestradorTraducoes` com `FakeManipuladorMidia`, prevenção de deadlock em `tests/e2e/test_mkv.py`, guarda de `.req_cache` em `iniciar.bat` e isolamento de importação da `interface_classica.py`.

### Modificado
- Fixadas faixas de versão seguras em `requirements.txt` para `customtkinter`, `pysubs2`, `requests`, `pytest`, `pytest-asyncio`, `pytest-mock` e `pyinstaller` (mantendo `googletrans==4.0.0-rc1` até a v2.11.0).
- Atualizada a interface clássica (`tradutor/interface_classica.py`) para usar `InfoVersao.titulo_janela`, suportar todos os contêineres de vídeo configurados na `FabricaProcessadores` (`.mkv`, `.mp4`, `.webm`, `.avi`, `.wmv`) e adotar `SincronizadorModalThread.executar_dialogo`.

### Corrigido
- Eliminado o deadlock infinito e o vazamento de dados `[MOCK]` no banco `cache_traducoes.db` em `tests/e2e/test_mkv.py`, sincronizando via `threading.Event` e isolando o cache em diretório temporário com encerramento garantido de mocks.
- Corrigido o script `iniciar.bat` para abortar com `exit /b 1` caso o `pip install` falhe mesmo após contingência SSL, evitando gravar `venv\.req_cache` indevidamente.
- Corrigido o mapeamento de faixas de legenda na extração via FFmpeg em contêineres não-MKV (`.mp4`, `.webm`, `.avi`, `.wmv`) no `ManipuladorMkv.extrair_trilha`, priorizando `-map 0:s:<indice_relativo>` com fallback para `-map 0:<track_id>`.
- Removido o efeito colateral de tema/aparência no nível de módulo durante a importação de `tradutor/interface_classica.py`.

---

## [2.9.3] - 2026-11-22

### Adicionado
- Suíte de testes de regressão cobrindo orçamento de caracteres, integridade de cancelamento com preservação de legendas pré-existentes, sonda única Half-Open, jitter no backoff, propagação integral de `ConfiguracaoPipeline`, isolamento do CLI sem gravação em disco, compartilhamento de cache na fila e persistência em lote de textos extensos.
- Proteção anti-exclusão acidental (`_limpar_legenda_intermediaria`) que preserva arquivos de legenda pré-existentes do usuário quando a operação é cancelada ou falha.
- Propriedade pública `delimitadores` em `ParticionadorTexto` e método gancho `deve_copiar_sem_traduzir()` em `ProcessadorArquivoBase`.

### Modificado
- Fatiamento de lotes com duplo critério no `ServicoTraducao` respeitando simultaneamente limite de linhas e teto de caracteres (`3500 chars`).
- Escrita de arquivo de legenda traduzido promovida via gravação temporária atômica (`os.replace`) com preservação de extensão.
- Controle de concorrência no `MotorTraducaoGoogle`: sonda única em estado Half-Open sob lock com validação prévia de destino, liberação garantida em `finally` e backoff exponencial com jitter.
- Propagação integral dos parâmetros de `ConfiguracaoPipeline` pelo `OrquestradorTraducoes` e `FabricaProcessadores` até `ProcessadorArquivoBase` e `ProcessadorMkv`, eliminando a mutação de `preferencias.json` no CLI (`--force-whisper`).
- Compartilhamento da instância de `CacheTraducoes` entre todos os arquivos da fila no `OrquestradorTraducoes` e remoção de atributos não utilizados em `CacheTraducoes`.
- Otimização do fallback em lote no `ServicoTraducao`: isolamento de linhas pendentes em acertos parciais e eliminação de pausas desnecessárias em hits de cache.
- Otimização de performance de CPU no `GerenciadorGlossario`: compilação unificada de expressão regular combinada para termos de glossário com preservação determinística dos hashes SHA-256 Golden Master e restauração em passagem única.
- Persistência em lote via `put_many` no `TradutorTextosExtensos`, eliminação de leituras SQLite redundantes após `get_many` e suporte a cache de blocos legitimamente idênticos ao original.
- Desacoplamento tardio (*lazy import*) de portas de mídia em `contratos.py` via `__getattr__`.
- Instalação sob demanda do MKVToolNix em `InstaladorDependencias` simplificada para `winget` (`MoritzBunkus.MKVToolNix`) sem URL quebrada de pacote portátil, acompanhada de barra de progresso indeterminada no `ModalDependencias`.

### Corrigido
- Formatação de espaços residuais no escudo de tags ao redor de marcações HTML/ASS e antes de pontuações de fim de sentença.
- Anexação de pontuação de fechamento ao bloco particionado em `ParticionadorTexto`.
- Travamento potencial da trava Half-Open no `MotorTraducaoGoogle` quando `dest_lang` inválido ou exceção ocorria antes do registro de resultado.
- Proteção contra `AttributeError` no CLI headless (`tradutor/cli.py`) quando `sys.stdout` ou `sys.stderr` estiverem `None` em executáveis `--windowed`.
- Mensagem de log para legendas avulsas (`ProcessadorSrt`) com idioma de origem igual ao destino, removendo a indicação incorreta de legenda transcrita.

---

## [2.9.2] - 2026-11-18

### Adicionado
- Suite de 22 testes de regressao dedicados (`test_boost_regressoes.py`) para protecao contra vazamentos, condicoes de corrida e quebras de contratos.
- Metodo thread-safe `remover_arquivo_fila` no `OrquestradorTraducoes`, sincronizado com o `ControladorApp` e acoes da interface grafica para cancelamento dinamico de itens pendentes na fila.
- Suporte a `--force-whisper` e alias `--json` no CLI headless, com propagacao fiel do idioma de origem detectado (`source_lang_detected`).

### Modificado
- Integracao de `I18n.inicializar()` nos pontos de entrada principal e classico, respeitando a preferencia de idioma da interface salva no `preferencias.json`.
- Restricao do seletor de arquivos de video no modal Whisper para extensoes suportadas pela fabrica (`.mkv`, `.mp4`, `.avi`, `.webm`, `.wmv`).
- Alinhamento de limites hexagonais do `ProcessadorMkv`: checagem de binarios externos condicionada ao `AdaptadorMkvToolNixFFmpeg` e fallback restrito a legendas `.ass` e `.srt`.

### Corrigido
- Falha de `AttributeError` em `PainelSeletorWhisper._exibir_resultado_diagnostico` com a adocao de `Idiomas.rotular_origem`.
- Falha de `NameError: name 'I18n' is not defined` em `InterfaceGrafica.perguntar_atualizacao` da interface classica.
- Deadlock logico no `OrquestradorTraducoes` que mantinha `_is_running=True` permanentemente em caso de idioma de destino invalido ou `auto`.
- Condicao invertida da diretiva `# Alias:` em `salvar_glossario_arquivo`, preservando aliases de videos com titulos curtos e associando aliases em `auto_alimentar` quando `anime_title` for fornecido.
- Normalizacao de separadores (`-` e `_`) no casamento de titulos e aliases de glossarios locais.
- Copia indevida de glossarios de producao para pastas temporarias de testes via `garantir_estrutura_glossarios`.
- Fallback hierarquico e prevencao de gravacao de traducoes parciais/hibridas no cache SQLite em `TradutorTextosExtensos`.
- Deadlock do subprocesso `whisperfile.exe` no Windows por esgotamento de buffers de pipe de 64 KB, substituido por redirecionamento via `TemporaryFile` e encerramento limpo via `taskkill`.
- Ativacao de `PRAGMA synchronous=NORMAL` em todas as conexoes de trabalho do SQLite WAL em `CacheTraducoes`.
- Condicao de corrida e escrita atomica segura com arquivos temporarios isolados por thread/processo em `PreferenciasUsuario`.
- Vazamento de arquivos temporarios no cancelamento do `ProcessadorArquivoBase` e protecao contra exclusao acidental do arquivo de origem.
- Falha de `WinError 3` no Windows ao processar arquivos no diretorio corrente (`os.makedirs('')`).
- Falha de tipo em caminhos absolutos e objetos `Path` no AniList (`limpar_nome_anime`).

---

## [2.9.1] - 2026-11-16

### Adicionado
- Checagem automatica e assincrona de atualizacao ao iniciar (`ControladorApp`), com dialogo nativo de confirmacao ao usuario e opcao configuravel (`verificar_atualizacoes_ao_iniciar`) no modal de Configuracoes.
- Modulo CLI headless sanitizado (`tradutor/cli.py`) para automacao via terminal e integracao de pipelines com argumentos `--dest`, `--force-whisper` e `--json`.
- Repositorio desacoplado de modelos Whisperfile (`RepositorioModelosWhisper`), com download streaming atomico (`.part`) e catalogo isolado.
- Perfil consolidado de hardware e midia (`PerfilHardwareMidia`) com arvore de decisao de modelo de IA puramente deterministica no `RecomendadorModeloWhisper`.
- Sincronizador de threads na UI (`SincronizadorModalThread`) para chamadas sincronas padronizadas e thread-safe.
- Gerenciador de estado da fila desacoplado (`GerenciadorFila`) em Python puro, testavel sem inicializar bibliotecas visuais de interface.
- Contratos de execucao imutaveis (`ConfiguracaoPipeline`) e protocolo de interacao (`InteracaoUsuarioPort`) para integracao direta com ecossistemas externos (como Omnime).
- Suporte a diretiva `# Alias:` e limpeza automatica de marcadores de temporada (`SxxExx`) na sincronizacao de glossarios via AniList.

### Modificado
- Refatoracao do `ModalConfiguracoes` com metodos de fabrica de componentes (`_criar_frame_card`, `_criar_dropdown`, `_criar_botao`, `_criar_switch`, `_criar_label_secao`), reduzindo o boilerplate de estilo e mantendo o raio de card padronizado (`raio_card=2`).
- Interface grafica utilitaria Desktop v2.9.1 calibrada com layout compacto de 2 colunas, grade tabular densa de 30px e badges discretos.
- Suporte a variacoes regionais de idioma de destino (ex.: `pt-br`, `pt_br`, `por` convertidos deterministicamente para `pt`).
- Normalizacao de sufixo de arquivos de video gerados para `_PT.mkv`.

### Corrigido
- Calibracao do tema visual MS-DOS Retro para monocromia autentica de fosforo verde (`#33ff33` sobre preto puro, sem ambar) com conformidade estrita aos testes de contraste WCAG AAA.
- Persistencia definitiva do tema visual escolhido pelo usuario ao reiniciar o aplicativo atraves de `inicializar_tema()` no ponto de entrada `TradutorLegendas26.py`.
- Bloqueio de multiplexacao indevida quando o disjuntor de rede abre durante a traducao, descartando legendas incompletas e propagando codigo de erro para o CLI.

---

## [2.9.0] - 2026-11-10

### Adicionado
- Desacoplamento completo de binários sob licença GPLv2 (`mkvmerge.exe` e `mkvextract.exe`) dos executáveis `.exe` das Releases (100% MIT), acompanhado do serviço `InstaladorDependencias` (`tradutor/instalador_dependencias.py`) e da janela `ModalDependencias` (`tradutor/ui/modal_dependencias.py`) para download sob demanda ou seleção manual de outra pasta pelo usuário.
- Logger de produção (`tradutor/logger.py`) com retenção automática de 7 dias, teto diário de 20 MB por arquivo, sonda de escrita com fallback para `%LOCALAPPDATA%`, cabeçalho real do Windows 10/11 e captura global de exceções (`sys.excepthook` / `threading.excepthook`).
- Verificador de atualizações in-app (`tradutor/atualizador.py`) e créditos clicáveis na aba Sobre do `ModalConfiguracoes`.
- Sintetizador de acorde musical suave em memória RAM (`tradutor/som.py`) via `winsound.SND_MEMORY` ao concluir lotes de tradução, sem arquivos externos.
- Workflow de publicação automática de Releases por tag (`.github/workflows/release.yml`) extraindo notas do `CHANGELOG.md` e gerando `SHA256SUMS.txt`.
- Testes de contrato de paridade de chaves e placeholders `{n}` para todos os catálogos i18n (`tradutor/locales/*.json`).

### Corrigido
- Falha crítica de assinatura em `CacheTraducoes.put_many` ao persistir sub-frases traduzidas a partir de dicionário (`Mapping[str, str]`), que lançava `TypeError` e acionava o bloco de exceção do `ServicoTraducao._traduzir_lote`, revertendo as falas já traduzidas para o idioma original (inglês) na 1ª execução de episódios inéditos.
- Isolamento *best-effort* de gravação no cache local (`_salvar_cache_seguro` e `_salvar_lote_cache_seguro`), impedindo que falhas de escrita no SQLite revertam legendas já traduzidas em memória.
- Filtro de proteção contra gravação de linhas contendo tokens sintéticos de glossário (`TKGLOSS{n}T`) no cache individual de Nível 2 durante o fluxo de sub-lote parcial.
- Isolamento do banco SQLite em diretório temporário durante a execução do teste E2E (`tests/e2e/test_srt_lote.py`), evitando gravação de entradas `[MOCK]` no banco local.
- Inicialização e sincronização automática da pasta `glossarios/` e `glossario.txt` a partir de `DIRETORIO_RECURSOS` (`_MEIPASS`) em `GerenciadorConfig.garantir_estrutura_glossarios`, corrigindo o botão `Abrir Pasta no Explorer` e a listagem inicial de animes no `ModalGrimorio` quando executado via binário `.exe` (`--onefile`).

---

## [2.8.0] - 2026-10-29

### Adicionado
- Módulo opcional de transcrição local de áudio via Mozilla Whisperfile (`tradutor/transcritores/`) sob o contrato `ITranscritor`, com suporte aos modelos `tiny`, `small`, `medium` e `large-v3` e download sob demanda para a pasta `bin/`.
- Recomendador acústico e de hardware (`RecomendadorModeloWhisper`) que inspeciona duração do vídeo, idioma da faixa de áudio, presença de música de fundo/efeitos sonoros (`ffmpeg silencedetect`) e memória RAM livre via `GlobalMemoryStatusEx`.
- Botão individual `Analisar IA` nos cards da fila de processamento (`CardArquivo`), exibido automaticamente apenas para vídeos sem legenda embutida.
- Suporte nativo a múltiplos contêineres de vídeo (`.mkv`, `.mp4`, `.webm`, `.avi`, `.wmv`) com política configurável de formato de saída: conversão sem perda via *stream copy* para `.mkv` ou manutenção do contêiner original (`mov_text` para MP4, `webvtt` para WebM e `.srt` externo para AVI/WMV).
- Auto-alimentação opcional de glossários por obra integrada ao pipeline de tradução via API GraphQL do AniList (`auto_alimentar`).
- Arquivo `THIRD_PARTY_NOTICES.md` detalhando licenças e links de código-fonte de componentes externos (MKVToolNix sob GPLv2, Mozilla Whisperfile sob Apache 2.0/MIT e FFmpeg).

### Alterado
- Localização completa de todas as abreviações e siglas de idiomas nos 5 idiomas da interface (`pt-br`, `en`, `es`, `ja`, `zh-cn`), eliminando siglas latinas em japonês e chinês.
- Isolamento de instâncias de `Translator` por thread (`threading.local`) em `MotorTraducaoGoogle` e compartilhamento do estado do Circuit Breaker entre todos os arquivos da fila no `OrquestradorTraducoes`.
- Otimização do `ServicoTraducao` para consulta parcial em lote (`get_many`) e persistência individual de sub-frases traduzidas (`put_many`) no SQLite WAL.
- Ajuste de lookarounds na expressão regular do escudo anti-alucinação (`GerenciadorGlossario.apply_shield`) para proteger siglas terminadas em pontuação (ex.: `U.A.`).

### Corrigido
- Regressão de estado visual na fila ao remover um arquivo pendente durante a execução de um lote em andamento, preservando o botão `CANCELAR` e impedindo o disparo duplicado de threads no `OrquestradorTraducoes`.
- Criação automática do diretório `tests/output/` e ajuste de inicialização da flag `_is_running` no teste E2E (`tests/e2e/test_srt_lote.py`) para execução no GitHub Actions.

---

## [2.7.0] - 2026-10-17

### Adicionado
- Nova interface gráfica moderna inspirada no LosslessCut (`tradutor/interface.py` e pacote `tradutor/ui/`), com sidebar de parâmetros, fila em cards dinâmicos e gaveta retrátil de logs.
- Preservação da interface clássica em `tradutor/interface_classica.py` e ponto de entrada dedicado `TradutorLegendas26_Classico.py`.
- Sistema de internacionalização desacoplado (`tradutor/i18n.py` e catálogos JSON em `tradutor/locales/`) para 5 idiomas (`pt-br`, `en`, `es`, `ja`, `zh-cn`).
- Suporte a 4 temas visuais (`escuro`, `claro`, `alto_contraste`, `ms_dos`) com validação matemática de contraste WCAG 2.x.
- Modais dedicados para Configurações (`ModalConfiguracoes`), Grimório de Glossários (`ModalGrimorio`) e Visualizador de Logs.
- Script de empacotamento automatizado via PyInstaller (`packaging/build.py`) gerando executáveis standalone (`TradutorLegendas.exe` e `TradutorLegendas_Classico.exe`).
- Contratos formais imutáveis (`LinhaProtegida`, `ResultadoTraducaoLinha`, `EscudoTagsPort` e `CacheTraducaoPort` em `tradutor/contratos.py`).

### Alterado
- Extração das regras de negócio do AniList para o módulo de domínio `tradutor/anilist.py`, mantendo `alimentar_glossario.py` como wrapper CLI enxuto.
- Ativação do modo WAL (`PRAGMA journal_mode=WAL`) e buscas em lote fatiadas (`get_many` / `put_many`) no `CacheTraducoes`.

---

## [2.6-classic] - 2026-10-09

### Adicionado
- Arquitetura MVC desacoplada (`InterfaceGrafica`, `ControladorApp`, `OrquestradorTraducoes`) e padrões Strategy/Factory (`FabricaProcessadores`, `ProcessadorMkv`, `ProcessadorSrt`).
- Escudo anti-alucinação por tokenização reversível (`GerenciadorGlossario`) com suporte a glossários globais e por obra.
- Circuit Breaker thread-safe no `MotorTraducaoGoogle` e fallback sequencial resiliente no `ServicoTraducao`.
- Suíte inicial de testes unitários com `pytest` e workflow de Integração Contínua no GitHub Actions (`.github/workflows/tests.yml`).
- Licença MIT oficial do repositório.

