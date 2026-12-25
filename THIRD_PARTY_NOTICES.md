# Avisos de Software de Terceiros (Third-Party Notices)

O código-fonte original do projeto **Tradutor de Legendas** é licenciado sob a **Licença MIT** (consulte o arquivo [LICENSE](LICENSE)).

Para executar operações de multiplexação de contêineres, extração de faixas de mídia e transcrição acústica opcional, o aplicativo interage com ferramentas externas independentes via linha de comando (comunicação interprocessos isolada sob Windows Job Objects, caracterizando agregação simples nos termos da FAQ oficial da Free Software Foundation).

Abaixo estão listados os avisos de direitos autorais, licenças e links para obtenção do código-fonte dos componentes de terceiros utilizados ou suportados pelo ecossistema:

---

## 1. MKVToolNix (`mkvmerge` e `mkvextract`)

- **Autor / Copyright:** Copyright (c) Moritz Bunkus e colaboradores.
- **Licença:** GNU General Public License, Version 2 (GPLv2).
- **Forma de Integração:** Executado exclusivamente como processo externo independente via linha de comando (`mkvmerge -J`, `mkvmerge -o`, `mkvextract tracks`), sem linkagem estática ou dinâmica com o código C# / .NET 9 deste repositório e sem qualquer modificação nos binários originais.
- **Política de Distribuição nas Releases (100% MIT):** Os pacotes publicados nas Releases do GitHub (`TradutorLegendas-v*-win64.zip` e `TradutorLegendas-v*-Setup.exe`, contendo `TradutorLegendas.exe` Single-File e `TradutorLegendas.Cli.exe` Native AOT) **não trazem binários sob licença GPLv2 embutidos**. Caso o usuário deseje processar arquivos de vídeo e `mkvmerge.exe` / `mkvextract.exe` não sejam detectados na pasta local (`mkvtoolnix/`), na instalação padrão do Windows (`%ProgramFiles%\MKVToolNix`) ou em outra pasta configurada pelo usuário, o aplicativo exibe uma janela de escolha permitindo baixá-los sob demanda ou apontar uma instalação já existente no computador.
- **Texto Integral da Licença GPLv2:** https://www.gnu.org/licenses/old-licenses/gpl-2.0.html
- **Código-Fonte Oficial do MKVToolNix:**
  - Página oficial de código-fonte: https://mkvtoolnix.download/source.html
  - Repositório Git oficial: https://gitlab.com/mbunkus/mkvtoolnix

---

## 2. Mozilla Whisperfile / Llamafile (`whisper.cpp` + Cosmopolitan Libc)

- **Autores / Copyright:**
  - **Llamafile / Whisperfile:** Copyright (c) Mozilla Foundation, Justine Tunney e colaboradores.
  - **whisper.cpp:** Copyright (c) Georgi Gerganov e colaboradores.
  - **Modelos Whisper:** Copyright (c) OpenAI.
- **Licenças:**
  - **Llamafile / Cosmopolitan:** Apache License, Version 2.0 (https://www.apache.org/licenses/LICENSE-2.0).
  - **whisper.cpp e Pesos Whisper:** MIT License (https://opensource.org/licenses/MIT).
- **Forma de Integração:** Os executáveis do Whisperfile e o runtime GPU Vulkan (`whisper-vulkan-win-x64.zip`) não são distribuídos dentro deste repositório Git. Quando o usuário opta por utilizar a transcrição local de áudio, o aplicativo realiza o download sob demanda diretamente das fontes oficiais para a pasta local `bin/` do usuário.
- **Repositórios e Código-Fonte Oficial:**
  - Mozilla Llamafile (GitHub): https://github.com/Mozilla-Ocho/llamafile
  - Mozilla Whisperfile (Hugging Face): https://huggingface.co/Mozilla/whisperfile
  - whisper.cpp (GitHub): https://github.com/ggml-org/whisper.cpp

---

## 3. FFmpeg (`ffmpeg` e `ffprobe`)

- **Autor / Copyright:** Copyright (c) FFmpeg Developers.
- **Licença:** GNU Lesser General Public License (LGPL) v2.1+ ou GNU General Public License (GPL) v2+, dependendo das flags de compilação do binário instalado no sistema do usuário.
- **Forma de Integração:** Invocado opcionalmente como processo externo via linha de comando quando disponível no ambiente do usuário.
- **Informações Legais e Código-Fonte Oficial:** https://ffmpeg.org/legal.html e https://ffmpeg.org/download.html

---

## 4. Componentes .NET 9 e Bibliotecas Empacotadas

Os componentes distribuídos nos executáveis de produção (`TradutorLegendas.exe` Single-File Self-Contained e `TradutorLegendas.Cli.exe` Native AOT) possuem licenças permissivas compatíveis com a distribuição MIT:

- **.NET 9 Runtime (`dotnet/runtime`):** MIT License — Copyright (c) .NET Foundation and Contributors (https://github.com/dotnet/runtime).
- **Avalonia UI (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Fonts.Inter`):** MIT License — Copyright (c) AvaloniaUI OÜ e colaboradores (https://github.com/AvaloniaUI/Avalonia).
- **Microsoft.Data.Sqlite:** MIT License — Copyright (c) .NET Foundation and Contributors (https://github.com/dotnet/efcore).
- **SQLitePCLRaw (`SQLitePCLRaw.bundle_e_sqlite3` / `e_sqlite3.dll`):** Apache License 2.0 — Copyright (c) Eric Sink (https://github.com/ericsink/SQLitePCL.raw); biblioteca nativa **SQLite** em Domínio Público (https://www.sqlite.org/copyright.html).

*(Apenas em tempo de teste/desenvolvimento, não empacotados na distribuição final: **xUnit** sob Apache License 2.0 e **Avalonia.Headless.XUnit** sob MIT License.)*
