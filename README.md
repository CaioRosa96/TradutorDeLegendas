# Tradutor de Legendas

![GitHub Actions Workflow Status](https://img.shields.io/github/actions/workflow/status/CaioRosa96/TradutorDeLegendas/tests.yml?style=flat-square&label=Testes%20CI)
![.NET 9](https://img.shields.io/badge/.NET-9%20%7C%20C%23%2013-512BD4?style=flat-square)
![Avalonia UI](https://img.shields.io/badge/UI-Avalonia%2011-0D6EFD?style=flat-square)
![Licença](https://img.shields.io/badge/Licen%C3%A7a-MIT-green?style=flat-square)

O **Tradutor de Legendas** é uma ferramenta desktop e CLI desenvolvida em **C# 13 / .NET 9** para automação do ciclo completo de extração, transcrição opcional de áudio via IA local, tradução concorrente e multiplexação de legendas em vídeos (`.mkv`, `.mp4`, `.webm`, `.avi` e `.wmv`), bem como legendas avulsas (`.srt`, `.ass`, `.ssa`, `.txt`). O sistema combina **Avalonia UI** (executável Single-File) com uma CLI compilada em **Native AOT**, cache persistente SQLite WAL em dois níveis, tolerância a falhas e proteção anti-alucinação via glossários dinâmicos.

---

## Uso Rápido (Instalador e Versão Portátil para Windows)

Não é necessário instalar o SDK do .NET para usar o aplicativo:

1. Acesse a página de [**Releases**](https://github.com/CaioRosa96/TradutorDeLegendas/releases/latest) e escolha uma opção:
   - **Instalador Windows (Recomendado):** baixe e execute **`TradutorLegendas-v*-Setup.exe`**. Instala por usuário em `%LocalAppData%\Programs\TradutorLegendas` sem exigir privilégios de administrador e preserva `.env`, `preferencias.json`, `cache_traducoes.db*`, `glossario.txt`, `glossarios/` e `bin/` em atualizações (removendo automaticamente pastas `_internal/` herdadas da `v2.x`).
   - **Versão Portátil:** baixe e extraia **`TradutorLegendas-v*-win64.zip`** em uma pasta com permissão de escrita e execute `TradutorLegendas.exe` (interface gráfica) ou `TradutorLegendas.Cli.exe` (linha de comando Native AOT).
2. Arraste seus vídeos ou legendas para a janela, escolha o idioma de destino e clique em **Iniciar Tradução**.

> [!WARNING]
> **Aviso do Windows SmartScreen ("O Windows protegeu o computador"):**
> Como este é um projeto independente de código aberto sem certificado pago de assinatura digital (EV Code Signing), o Windows pode exibir um alerta na primeira execução.
> Para prosseguir, clique em **Mais informações** e depois em **Executar assim mesmo**. Você pode conferir a integridade dos binários no arquivo `SHA256SUMS.txt` publicado junto à Release.

---

## Funcionalidades Principais

- **Tradução Concorrente e Multi-Provedor Plugável:** Suporta Google Translate como padrão gratuito sem chave, além de adaptadores opcionais para **DeepL**, **Google Gemini** e endpoints compatíveis com **OpenAI** (Ollama, LM Studio, vLLM) configurados exclusivamente via variáveis de ambiente ou arquivo `.env`.
- **Cache Local Inteligente em Dois Níveis (SQLite WAL):** Armazena assinaturas SHA-256 de blocos inteiros e de linhas individuais (`PRAGMA user_version = 1`), 100% retrocompatível com bancos `cache_traducoes.db` da série `v2.x`.
- **Escudo Anti-Alucinação (`EscudoGlossario`):** Substitui nomes próprios, siglas com pontuação e tags ASS/HTML por tokens `TKGLOSS{n}T` antes do envio ao motor de tradução e restaura os originais após a resposta, com glossários específicos por obra em `glossarios/` e extração via API GraphQL do AniList.
- **Codecs Nativos de Legendas:** Leitura e gravação nativas de `.ass`/`.ssa`, `.srt`, MicroDVD, MPL2 e `.tmp` com paridade validada por *Golden Tests*.
- **Transcrição Opcional de Áudio com Aceleração GPU (Whisperfile / `whisper.cpp`):** Detecção multi-fabricante de GPU e VRAM dedicada 64-bit via **DXGI/Vulkan nativo** (sem WMI), recomendador automático de modelo (`tiny`, `small`, `medium`, `large-v3`), download sob demanda de modelos e runtime Vulkan (`whisper-vulkan-win-x64.zip`) com fallback automático GPU -> CPU.
- **Suporte Multi-Contêiner e Isolamento via Windows Job Objects:** Extração e remultiplexação sem perda via `MKVToolNix` e `FFmpeg` (Mera Agregação), com encerramento garantido de subprocessos filhos em cancelamentos.
- **Auto-Update Seguro (`SHA-256`):** Verifica GitHub Releases, valida `SHA256SUMS.txt` em tempo constante, aplica proteção contra *ZipSlip* e realiza atualização *in-place* com backup `.bak` e rollback automático.
- **Interface Multilíngue e Temas WCAG:** 5 idiomas (`pt-br`, `en`, `es`, `ja`, `zh-cn`) e 4 temas (incluindo alto contraste e modo fósforo verde).

---

## Uso via Linha de Comando (`TradutorLegendas.Cli.exe`)

O binário Native AOT `TradutorLegendas.Cli.exe` oferece inicialização instantânea para automação e integrações externas (também acessível via delegação transparente por `TradutorLegendas.exe --check` / `--headless`):

```powershell
# Autodiagnóstico de ambiente (MKVToolNix, FFmpeg, GPU/VRAM, permissões e SQLite WAL)
.\TradutorLegendas.Cli.exe --check --json

# Tradução headless de vídeo ou legenda avulsa com saída estruturada JSON
.\TradutorLegendas.Cli.exe --headless -i "episodio_01.mkv" --dest pt --json

# Forçar transcrição Whisper com aceleração GPU automática e provedor alternativo
.\TradutorLegendas.Cli.exe --headless -i "video.mp4" --dest pt --enable-whisper --whisper-device auto --provider gemini

# Alimentar glossário interativamente via AniList
.\TradutorLegendas.Cli.exe --feed-glossary
```

---

## Arquitetura da Solução (`TradutorLegendas.sln`)

O projeto adota **Arquitetura Hexagonal (Ports & Adapters)** com separação estrita de responsabilidades entre 8 projetos de produção e 3 projetos de testes:

| Projeto | Camada / Responsabilidade |
| :--- | :--- |
| `src/Tdl.Domain` | Núcleo puro sem dependências externas: contratos imutáveis, portas (`Ports.cs`), `EscudoGlossario`, `Idiomas`, `DocumentoLegenda`, `ParticionadorTexto`, `ArvoreRecomendacaoWhisper` e `InfoVersao`. |
| `src/Tdl.Application` | Casos de uso e orquestração: `OrquestradorTraducoes`, estratégias `ProcessadorVideo` / `ProcessadorLegendaAvulsa`, `ServicoTraducao`, `TradutorTextosExtensos`, `TranscritorResiliente` e `ServicoDiagnosticoSistema`. |
| `src/Tdl.Adapters.Persistence` | Persistência local: `RepositorioCacheSqlite` (WAL + `user_version = 1`), `PreferenciasUsuarioRepository` e `CarregadorGlossarioDisco`. |
| `src/Tdl.Adapters.Translation` | Provedores HTTP (`Google`, `DeepL`, `Gemini`, `OpenAI-compat`), `DisjuntorRede`, `ConfiguracaoAmbienteSegura` (`.env`) e cliente AniList GraphQL com serialização source-generated (`TranslationJsonContext`). |
| `src/Tdl.Adapters.Media` | Adaptadores externos sob `WindowsJobObjectGuard`: `AdaptadorMkvToolNixFfmpeg`, codecs de legendas (`ASS/SSA`, `SRT`, `TMP`, `MicroDVD/MPL2`), `DxgiGpuProbe`, `DetectorHardwareGpu`, `MotorWhisperCpp`, `MotorWhisperfile` e `InstaladorDependenciasWinget`. |
| `src/Tdl.Presentation` | Camada Zero-GUI (sem dependência de Avalonia): `ControladorApp`, `GerenciadorFila`, Presenters (`Dependencias`, `Grimorio`, `Tema`, `WhisperGpu`), `ServicoI18n` (`Locales/*.json`), `CatalogoTemas`, `LoggerRotativo` e auto-updater (`VerificadorAtualizacao`, `AplicadorAtualizacaoDiretorio`). |
| `src/Tdl.Cli` | Executável `TradutorLegendas.Cli.exe` compilado com **Native AOT** (`PublishAot=true`, `TdlCliJsonContext`). |
| `src/Tdl.Desktop` | Interface desktop `TradutorLegendas.exe` em **Avalonia UI 11.2.5** (Single-File Self-Contained), views, modais, `ThemeManager`, `SintetizadorSomWav` e fast-path CLI. |

---

## Desenvolvimento, Build e Empacotamento

### Pré-requisitos
- **.NET 9 SDK** (`9.0.x`).
- **Visual Studio Build Tools com C++** (carga de trabalho *"Desenvolvimento para desktop com C++"*) — necessário apenas para publicar `TradutorLegendas.Cli.exe` em **Native AOT**.
- *(Opcional)* **Inno Setup 6 (`ISCC.exe`)** — necessário apenas para compilar o instalador `TradutorLegendas-v*-Setup.exe`.
- *(Opcional para vídeos)* **MKVToolNix** e **FFmpeg** na pasta local (`mkvtoolnix/`), em `%ProgramFiles%\MKVToolNix` ou configurados no assistente interno da interface.
- *(Opcional para provedores alternativos)* Crie um arquivo `.env` a partir de [`.env.example`](.env.example).

### Comandos Principais (PowerShell)

```powershell
# Restaurar e compilar a solução completa com avisos tratados como erro
dotnet restore TradutorLegendas.sln
dotnet build TradutorLegendas.sln -c Release -m:1 -warnaserror

# Executar os 95 testes automatizados (Domínio, Aplicação, Integração, Golden Tests e Avalonia Headless)
$env:DOTNET_ROLL_FORWARD = "Major"
dotnet test TradutorLegendas.sln -c Release --no-build -m:1

# Executar a interface gráfica em modo desenvolvimento
dotnet run --project src/Tdl.Desktop/Tdl.Desktop.csproj -c Release

# Gerar pacote portátil (.zip), instalador Inno Setup (.exe) e SHA256SUMS.txt
pwsh -NoProfile -ExecutionPolicy Bypass -File packaging/build.ps1 -ComInstalador
```

### Estrutura de Diretórios

```text
TradutorLegendas.sln
Directory.Build.props
src/
  Tdl.Domain/                  # Núcleo puro, portas e regras de domínio
  Tdl.Application/             # Orquestração, estratégias e diagnóstico --check
  Tdl.Adapters.Persistence/    # SQLite WAL, preferências e glossários em disco
  Tdl.Adapters.Translation/    # Motores de tradução, disjuntor e AniList
  Tdl.Adapters.Media/          # MKVToolNix/FFmpeg, codecs, DXGI/GPU e Whisper
  Tdl.Presentation/            # Presenters Zero-GUI, i18n, temas, logs e updater
  Tdl.Cli/                     # Executável CLI Native AOT
  Tdl.Desktop/                 # Interface Avalonia UI Single-File
tests/
  Tdl.Domain.Tests/            # Testes de domínio e Golden Tests do escudo
  Tdl.Application.Tests/       # Testes de casos de uso e Presenters Zero-GUI
  Tdl.Integration.Tests/       # SQLite, mídia, CLI JSON, codecs e Avalonia Headless
  GoldenData/                  # Vetores Golden Master (cache, glossário, CLI, legendas)
packaging/
  build.ps1                    # Automação de publicação, ZIP, Inno Setup e SHA256SUMS
  generate-release-notes.ps1   # Extrator de notas da Release a partir do CHANGELOG.md
  tradutor_setup.iss           # Script do instalador Windows Inno Setup 6
docs/
  INDICE.md                    # Índice de documentação viva e histórico arquivado
```

---

## Documentação e Histórico

- [Histórico de Versões (CHANGELOG.md)](CHANGELOG.md)
- [Índice de Documentação e Histórico Técnico (docs/INDICE.md)](docs/INDICE.md)

---

## Licença e Avisos de Terceiros

- **Código-Fonte do Projeto:** Licenciado sob a **Licença MIT** ([LICENSE](LICENSE)).
- **Ferramentas Externas e Componentes Empacotados:**
  - **MKVToolNix** (`GPLv2`) e **FFmpeg** (`LGPLv2.1+` / `GPLv2+`): nunca embutidos nas Releases; acionados exclusivamente como processos externos independentes (Mera Agregação).
  - **Mozilla Whisperfile / `whisper.cpp`:** baixados sob demanda pelo usuário para `bin/` (`Apache 2.0` / `MIT`).
  - **Componentes .NET 9 Empacotados:** Runtime `.NET 9` (`MIT`), `Avalonia UI` (`MIT`), `Microsoft.Data.Sqlite` (`MIT`) e `SQLitePCLRaw` (`Apache 2.0` / SQLite Domínio Público).
  - Consulte a relação completa em [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
