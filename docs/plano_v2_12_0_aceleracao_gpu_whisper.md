# Plano de Implementacao — Passo 4 (v2.12.0: Aceleracao GPU Universal e Diagnostico de VRAM no Whisper)

## Objetivo e Contexto

Este plano adapta e promove a proposta de aceleracao de transcricao local por GPU para a versao **v2.12.0** do **TradutorLegendas26**, partindo da base arquitetural consolidada na tag `v2.11.0`:

1. **Limitacao atual do binario CPU (`whisperfile`):** a transcricao local utiliza exclusivamente o executavel Mozilla Whisperfile (`v0.8.13`) em [tradutor/transcritores/whisperfile.py](../tradutor/transcritores/whisperfile.py), onde `-ng / --no-gpu` tem padrao ativo e nao ha bibliotecas pre-compiladas (`ggml-vulkan.dll`, `ggml-cuda.dll` ou `ggml-rocm.dll`), exigindo toolchains pesados em disco para compilacao em tempo de execucao e sem suporte a GPUs Intel (`OPENVINO = 0`).
2. **Inspecao previa apenas de CPU/RAM:** o [RecomendadorModeloWhisper](../tradutor/transcritores/recomendador.py) analisa RAM livre, nucleos de CPU, metadados MKV e acustica via FFmpeg, mas nao consulta hardware GPU, suporte a Vulkan/CUDA, VRAM livre real nem garante que o modelo escolhido caiba integralmente na VRAM (offload completo).
3. **Ausencia de pacote Vulkan Windows oficial no upstream:** verificacoes nas releases oficiais de `ggml-org/whisper.cpp` (serie `v1.9.x` / `b5907`) mostram pacotes Windows apenas para CPU/OpenBLAS (~9-21 MB) e CUDA (`cuda-11.8.0` ~731 MB / `cuda-12.4.0` ~702 MB), sem binario Vulkan x64 pronto. Por seguranca de supply-chain, o aplicativo nao deve baixar binarios de terceiros nao verificados.
4. **Objetivo da v2.12.0:** entregar diagnostico deterministico de GPU e VRAM livre para **NVIDIA, AMD e Intel**, validacao rigorosa de offload completo por modelo, runtime **Vulkan (`whisper-cli.exe` + `ggml-vulkan.dll`)** leve (~15-25 MB) compilado de forma reprodutivel via CI proprio com validacao `SHA-256`, reaproveitamento local de pesos `ggml-*.bin` extraidos dos `.llamafile` em `bin/`, roteamento polimorfico via fabrica mantendo fallback automatico para CPU (`MotorWhisperfile`), integracao integral em `ConfiguracaoPipeline` / CLI headless e UI modular com paridade nos 5 idiomas.

```mermaid
flowchart TD
    CFG["ConfiguracaoPipeline / PreferenciasUsuario\n(aceleracao_whisper: auto | gpu | cpu)"] --> FAB["FabricaTranscritores"]
    FAB --> DET["DetectorHardwareGPU\n(vulkan-1.dll + nvidia-smi + Registro 64-bit qwMemorySize)"]
    DET --> DEC{"GPU compativel e VRAM livre >= custo do modelo?"}
    DEC -- "Nao (ou modo cpu)" --> CPU["MotorWhisperfile (CPU portatil)"]
    DEC -- "Sim (Offload completo)" --> RT{"Runtime GPU pronto em bin/?"}
    RT -- "Nao" --> DL["Confirmacao do usuario + Download atomico SHA-256\n(CI Release Vulkan ~15-25 MB)"]
    RT -- "Sim" --> PESO["Extrair ggml-*.bin da raiz do .llamafile\n(streaming .bin.part -> os.replace)"]
    DL --> PESO
    PESO --> GPU["MotorWhisperCpp (whisper-cli.exe - Vulkan / CUDA)"]
    GPU -- "Falha runtime / VRAM" --> CPU
```

---

## Pontos para Revisao do Usuario

> [!IMPORTANT]
> **Supply-chain seguro e origem oficial do runtime Vulkan:** como o repositorio oficial `ggml-org/whisper.cpp` nao publica zip Windows com Vulkan habilitado, o pacote `whisper-vulkan-win-x64.zip` (licenca MIT, ~15-25 MB) sera gerado por workflow dedicado do proprio repositorio (`.github/workflows/runtime-gpu.yml` em `windows-latest` com LunarG Vulkan SDK e CMake `-DGGML_VULKAN=ON` sobre tag fixa do upstream) e publicado no GitHub Releases de `CaioRosa96/TradutorDeLegendas` acompanhado de `SHA256SUMS.txt`. Todo download no cliente validara o hash `SHA-256` antes da extracao, alem de proteger contra *Zip Slip* via `os.path.commonpath`.

> [!IMPORTANT]
> **Calibracao empirica do orcamento de VRAM:** em medicao real em placa **NVIDIA GeForce GTX 960** (2048 MB totais, Compute Capability `5.2`, driver `581.80`) com ambiente desktop Windows ativo, `nvidia-smi` reporta **`1033 MB` de VRAM livre**. O teto inicial de `1050 MB` do rascunho bloquearia injustamente o modelo `small`, cujo peso real inspecionado em `whisper-small.exe` e **`465.0 MB`** (~750-820 MB com buffers de computacao em `-mc 0`). Os limites calibrados para offload completo na `v2.12.0` sao:
> - `tiny`: `380 MB`
> - `small`: `900 MB`
> - `medium`: `2100 MB` (peso `ggml-medium.bin`: `1462.7 MB`)
> - `large-v3`: `3800 MB`

> [!NOTE]
> **Correcoes tecnicas sobre o Windows e sobre `.llamafile`:**
> - **Bug de 32 bits no WMI:** `Win32_VideoController.AdapterRAM` sofre overflow em 4 GB (`uint32`), distorcendo GPUs AMD/Intel modernas de 6 a 16 GB. A deteccao para AMD/Intel usara `winreg` em `HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}` lendo `HardwareInformation.qwMemorySize` (64 bits), filtrando adaptadores virtuais e distinguindo VRAM dedicada de memoria compartilhada (iGPU), combinada com checagem instantanea de `vulkan-1.dll` via `ctypes.WinDLL`.
> - **Estrutura interna real do `.llamafile`:** o prefixo `/zip/` visto em `.args` e apenas um ponto de montagem virtual da Cosmopolitan Libc. Dentro do arquivo ZIP real (`zipfile.ZipFile`), o peso fica na raiz como `ggml-small.bin` ou `ggml-medium.bin` (sem subpasta `/zip/`). A extracao deve ocorrer em streaming (chunks de 1 MB) para arquivo temporario `.bin.part` seguido de `os.replace`.

> [!NOTE]
> **Retrocompatibilidade total (Minor v2.12.0):** usuarios sem GPU dedicada, com VRAM insuficiente ou que mantenham `"aceleracao_whisper": "cpu"` continuarao operando exatamente como na `v2.11.0` com `MotorWhisperfile`, sem quebra de CLI, `ConfiguracaoPipeline` ou testes existentes.

---

## Decisoes Aprovadas (Estado: Implementado Localmente)

> [!NOTE]
> **Decisoes confirmadas pelo usuario e implementadas na v2.12.0:**
> - **Q1 (Backends na GUI):** Download automatico padronizado exclusivamente no pacote leve **Vulkan** do CI proprio (`whisper-vulkan-win-x64.zip`), mantendo suporte automatico de deteccao para runtime **CUDA** instalado manualmente em `bin/gpu-cuda/`.
> - **Q2 (Pesos `.bin` vs `.llamafile`):** Mantido o download padrao via `.llamafile` (`whisper-<modelo>.exe`) com extracao local sob demanda em streaming de `ggml-<modelo>.bin` (preservando o fallback CPU portatil).

---

## Alteracoes Propostas

### 1. Deteccao de Hardware GPU e Orcamento de VRAM (`tradutor/transcritores/`)

#### [NEW] `tradutor/transcritores/hardware_gpu.py`
- Value Object imutavel `@dataclass(frozen=True, slots=True) class InfoGPU`:
  - Campos: `disponivel: bool`, `fabricante: str` (`"nvidia"`, `"amd"`, `"intel"`, `"desconhecido"`), `nome: str`, `vram_total_mb: int`, `vram_livre_mb: int`, `vram_estimada: bool`, `suporta_vulkan: bool`, `suporta_cuda: bool`, `compute_cap: str = ""`.
- Classe `DetectorHardwareGPU` (~175 linhas):
  - Verificacao de driver Vulkan via `ctypes.WinDLL("vulkan-1.dll")` sem custo de subprocesso.
  - Consulta primaria NVIDIA via `nvidia-smi --query-gpu=name,memory.total,memory.free,compute_cap --format=csv,noheader,nounits` (`timeout=4`, `CREATE_NO_WINDOW` no Windows), obtendo VRAM total, **VRAM livre real** e arquitetura (`compute_cap`).
  - Fallback Windows via `winreg` na chave de adaptadores de video (`HardwareInformation.qwMemorySize` em 64 bits + `DriverDesc` + `AdapterString`), ignorando `Microsoft Basic Render Driver` e sinalizando `vram_estimada=True` para GPUs AMD/Intel ou memoria compartilhada em iGPUs.
  - Tabela `ORCAMENTO_VRAM_MB`: `{"tiny": 380, "small": 900, "medium": 2100, "large-v3": 3800}`.
  - Metodo puro `cabe_na_vram(modelo_id: str, info_gpu: InfoGPU) -> tuple[bool, str]` validando disponibilidade, suporte Vulkan/CUDA e margem livre para offload completo (100% na GPU).

#### [MODIFY] [tradutor/transcritores/recomendador.py](../tradutor/transcritores/recomendador.py)
- Estender os dataclasses imutaveis `PerfilHardwareMidia` e `DiagnosticoAudioWhisper` com campos retrocompativeis e valores padrao seguros: `gpu_nome: str = ""`, `gpu_fabricante: str = ""`, `vram_total_mb: int = 0`, `vram_livre_mb: int = 0`, `vram_estimada: bool = False`, `pode_usar_gpu: bool = False`, `motivo_gpu: str = "diag_gpu_nao_detectada"`.
- Injetar consulta opcional ao `DetectorHardwareGPU` em `analisar_arquivo()` (sem quebrar testes unitarios existentes baseados em `PerfilHardwareMidia` puro).
- Atualizar `decidir_modelo_perfil(perfil)` para priorizar modelos que caibam em offload completo na VRAM quando `perfil.pode_usar_gpu` for verdadeiro, mantendo a arvore atual para RAM/CPU.

---

### 2. Repositorio de Runtime GPU e Extracao Streaming de Pesos `.bin` (`tradutor/transcritores/`)

#### [NEW] `tradutor/transcritores/repositorio_runtime_gpu.py`
- Classe `RepositorioRuntimeGpu` (~170 linhas) separada de [RepositorioModelosWhisper](../tradutor/transcritores/repositorio_modelos.py) para manter coesao abaixo de 200 linhas (`perfil_caio §1`):
  - Catalogo `CATALOGO_RUNTIMES` com metadados de destino (`bin/gpu-vulkan/` para `whisper-cli.exe` + `ggml-vulkan.dll`; suporte a deteccao opcional em `bin/gpu-cuda/`), URL oficial de release e hash `SHA-256` esperado.
  - Metodo `resolver_executavel_gpu(backend: str = "auto") -> tuple[str, str] | None` priorizando `vulkan` (ou `cuda` quando configurado e presente).
  - Metodo `baixar_runtime_gpu(backend: str = "vulkan", progresso_cb=None, cancelado_cb=None) -> str` utilizando `httpx.stream("GET", ..., follow_redirects=True)` (padrao da `v2.11.0`), gravacao atomica `.zip.part` -> `os.replace`, verificacao obrigatoria `SHA-256`, protecao contra *Zip Slip* (`os.path.commonpath`) na descompactacao e limpeza segura em caso de cancelamento ou falha.

#### [MODIFY] [tradutor/transcritores/repositorio_modelos.py](../tradutor/transcritores/repositorio_modelos.py)
- Adicionar `caminho_peso_ggml(id_modelo: str) -> str | None` verificando `bin/ggml-<modelo>.bin`.
- Adicionar `garantir_arquivo_modelo_ggml(id_modelo: str, progresso_cb=None, cancelado_cb=None) -> str`:
  - Se `bin/ggml-<modelo>.bin` ja existir e for valido (`> 1 MB`), retorna seu caminho absoluto.
  - Se `bin/whisper-<modelo>.exe` existir localmente, abre com `zipfile.ZipFile`, localiza a entrada `ggml-<modelo>.bin` na raiz do arquivo ZIP (sem prefixo `/zip/`) e extrai em streaming (chunks de 1 MB) para `ggml-<modelo>.bin.part` seguido de `os.replace`, evitando novo download de rede.

---

### 3. Motor `whisper-cli`, Fabrica Polimorfica e Fallback Resiliente (`tradutor/transcritores/`)

#### [NEW] `tradutor/transcritores/whisper_cpp.py`
- Implementar `MotorWhisperCpp(ITranscritor)` (~165 linhas) reutilizando o padrao de encerramento limpo de processo (`_encerrar_processo` / `taskkill` no Windows e `CREATE_NO_WINDOW`) sem acoplar logica de roteamento ao `MotorWhisperfile`:
  - Executa `whisper-cli.exe -m <caminho_ggml_bin> -f <audio.wav> -osrt -l <idioma> -mc 0` (com flags especificas de backend quando aplicavel).
  - Suporta cancelamento cooperativo via `cancelado_cb`, timeout configuravel e deteccao do `.srt` gerado (`<audio>.srt` ou `<base>.srt`).
  - Lanca excecao especifica `ExcecaoErroRuntimeGpu(RuntimeError)` quando o subprocesso falhar por erro de inicializacao grafica, driver Vulkan/CUDA ou alocacao de VRAM.

#### [NEW] `tradutor/transcritores/fabrica.py`
- Implementar `TranscritorResiliente(ITranscritor)` e `FabricaTranscritores` (~115 linhas), seguindo o mesmo padrao da `FabricaTradutores` da `v2.11.0`:
  - `FabricaTranscritores.criar(id_modelo, aceleracao="auto", caminho_executavel=None, log_cb=None, ...) -> ITranscritor`:
    - Se `aceleracao == "cpu"`, retorna diretamente `MotorWhisperfile`.
    - Se `aceleracao in ("auto", "gpu")`, consulta `DetectorHardwareGPU`, valida `cabe_na_vram(id_modelo, info_gpu)` e verifica disponibilidade de `MotorWhisperCpp` + peso `ggml-*.bin` (extraindo automaticamente de `whisper-*.exe` se ja existir em disco).
    - Caso todos os pre-requisitos de GPU estejam satisfeitos, encapsula `MotorWhisperCpp` (primario) e `MotorWhisperfile` (fallback CPU automatico) em `TranscritorResiliente`: se `MotorWhisperCpp` lancar `ExcecaoErroRuntimeGpu` durante a execucao, registra aviso claro via `log_cb` e executa `MotorWhisperfile` sem abortar o lote (mantendo cancelamentos do usuario propagados imediatamente).

#### [MODIFY] [tradutor/transcritores/__init__.py](../tradutor/transcritores/__init__.py)
- Exportar `InfoGPU`, `DetectorHardwareGPU`, `RepositorioRuntimeGpu`, `MotorWhisperCpp`, `ExcecaoErroRuntimeGpu`, `TranscritorResiliente` e `FabricaTranscritores`.
- Manter [tradutor/transcritores/whisperfile.py](../tradutor/transcritores/whisperfile.py) focado exclusivamente no adaptador CPU portatil (`MotorWhisperfile`), preservando 100% da API publica e testes existentes.

---

### 4. Integracao com Contratos, Preferencias, Estrategia MKV e CLI

#### [MODIFY] [tradutor/config_usuario.py](../tradutor/config_usuario.py)
- Adicionar `"aceleracao_whisper": "auto"` (`"auto"`, `"gpu"`, `"cpu"`) e `"backend_gpu_whisper": "auto"` (`"auto"`, `"vulkan"`, `"cuda"`) em `PreferenciasUsuario.PADRAO`.

#### [MODIFY] [tradutor/contratos.py](../tradutor/contratos.py)
- Estender `ConfiguracaoPipeline` (mantendo valores padrao retrocompativeis) com:
  - `aceleracao_whisper: str = "auto"`
  - `baixar_runtime_gpu: bool = False`

#### [MODIFY] [tradutor/estrategias/processador_mkv.py](../tradutor/estrategias/processador_mkv.py)
- Atualizar `_transcrever_audio_mkv` para instanciar o motor via `FabricaTranscritores.criar(...)`, lendo `aceleracao_whisper` de `self.config` quando presente ou de `PreferenciasUsuario.obter("aceleracao_whisper", "auto")`, e registrando no log qual backend foi selecionado (`GPU Vulkan`, `GPU CUDA` ou `CPU Whisperfile` com motivo em caso de fallback).

#### [MODIFY] [tradutor/cli.py](../tradutor/cli.py)
- Adicionar flags opcionais ao parser headless:
  - `--whisper-device` (`choices=["auto", "gpu", "cpu"]`, default `"auto"`): controla `ConfiguracaoPipeline.aceleracao_whisper` sem mutar `preferencias.json`.
  - `--download-gpu-runtime` (`action="store_true"`): autoriza explicitamente em execucoes automatizadas o download verificado por SHA-256 do runtime Vulkan quando o hardware suportar offload e o runtime ainda nao estiver em `bin/`.

---

### 5. Interface Grafica Modular, Internacionalizacao (5 Idiomas) e CI

#### [NEW] `tradutor/ui/whisper_gpu_presenter.py`
- Presenter puro sem dependencia de Tkinter (`perfil_caio §1` — testavel sem renderizar janelas):
  - Calcula resumo de status da GPU, VRAM livre (`nvidia-smi` vs estimativa WMI/Registro), previsao de offload (`Offload GPU` vs `Fallback CPU` com chave i18n de motivo) e disponibilidade do runtime GPU para o modelo atualmente selecionado.

#### [NEW] `tradutor/ui/painel_gpu_whisper.py`
- Componente CustomTkinter compacto (~150 linhas) utilizando tokens de `CORES` (`tradutor/ui/tema.py`):
  - Exibe GPU detectada, VRAM livre, selecao de modo (`Automatico`, `Forcar GPU`, `Somente CPU`) e botao inline de download sob demanda do runtime Vulkan (~15-25 MB) com barra de progresso quando a GPU for compativel e o runtime ainda nao existir em `bin/`.

#### [MODIFY] [tradutor/ui/modal_whisper.py](../tradutor/ui/modal_whisper.py) e [tradutor/ui/config/aba_geral.py](../tradutor/ui/config/aba_geral.py)
- Integrar `PainelGpuWhisper` ao `PainelSeletorWhisper`, atualizando o diagnostico de `Analisar Video` com os dados de GPU/VRAM do `DiagnosticoAudioWhisper` sem inflar `modal_whisper.py`.

#### [MODIFY] `tradutor/locales/` ([pt-br.json](../tradutor/locales/pt-br.json), [en.json](../tradutor/locales/en.json), [es.json](../tradutor/locales/es.json), [ja.json](../tradutor/locales/ja.json), [zh-cn.json](../tradutor/locales/zh-cn.json))
- Adicionar chaves localizadas nos **5 idiomas** (mantendo paridade estrita de chaves/placeholders `{0}` e zero emojis decorativos) para:
  - Resumo de GPU/VRAM no diagnostico, selecao de aceleracao (`Auto` / `GPU` / `CPU`), status do runtime Vulkan e progresso/erros do download verificado.

#### [NEW] `.github/workflows/runtime-gpu.yml` e [MODIFY] [tradutor/versao.py](../tradutor/versao.py)
- Criar workflow reproduzivel no GitHub Actions para compilar `whisper-cli.exe` + `ggml-vulkan.dll` (`whisper.cpp` com `-DGGML_VULKAN=ON` em `windows-latest`), gerar `SHA256SUMS.txt` e publicar o pacote `whisper-vulkan-win-x64.zip` como asset da release do projeto.
- Atualizar `InfoVersao.NUMERO` para `"2.12.0"` somente na etapa final de entrega da versao, junto ao `CHANGELOG.md`.

---

## Plano de Verificacao

### Testes Automatizados
1. `tests/unit/test_hardware_gpu.py`:
   - Parsing de `nvidia-smi` (com VRAM total, livre e `compute_cap`), fallback `winreg` 64-bit (`qwMemorySize` > 4 GB sem overflow), filtragem de `Microsoft Basic Render Driver`, deteccao de `vulkan-1.dll` e limites de `cabe_na_vram` para `tiny` (`380 MB`), `small` (`900 MB`), `medium` (`2100 MB`) e `large-v3` (`3800 MB`).
2. `tests/unit/test_repositorio_runtime_gpu.py`:
   - Extracao em streaming de `ggml-small.bin` a partir da raiz de um `.llamafile` simulado via `zipfile.ZipFile` (com limpeza de `.part`), download mockado via `httpx.MockTransport`, rejeicao imediata de hash `SHA-256` divergente e bloqueio de *Zip Slip*.
3. `tests/unit/test_transcritor_whisper_cpp.py`:
   - Montagem do comando `whisper-cli.exe`, cancelamento cooperativo limpo (`taskkill` / `terminate`), `FabricaTranscritores` selecionando `MotorWhisperCpp` vs `MotorWhisperfile` e fallback automatico para CPU quando `ExcecaoErroRuntimeGpu` ocorrer.
4. `tests/unit/test_whisper_gpu_presenter.py`:
   - Validacao completa das regras de exibicao de status GPU/VRAM/offload sem instancia grafica Tkinter.
5. Execucao integral de regressao, contratos, paridade i18n (5 locales) e qualidade estatica:
   ```powershell
   .\venv\Scripts\pytest.exe tests\unit -v
   .\venv\Scripts\python.exe tests\e2e\test_srt_lote.py
   ```

### Verificacao Manual
1. Iniciar a aplicacao via `.\venv\Scripts\python.exe TradutorLegendas26.py`, abrir um MKV sem legendas e clicar em **Analisar Video e Recomendar Modelo**.
2. Confirmar exibicao da **NVIDIA GeForce GTX 960** e VRAM livre (~1033 MB com desktop ativo) no diagnostico, validando que `medium` (`2100 MB`) e recusado para offload GPU com explicacao clara enquanto `small` (`900 MB`) e aprovado para offload completo.
3. Autorizar o download do runtime GPU (Vulkan), validar o checksum `SHA-256`, confirmar a extracao automatica de `bin/ggml-small.bin` a partir de `bin/whisper-small.exe` sem baixar os pesos novamente e comparar o tempo real de transcricao frente ao processamento em CPU.
