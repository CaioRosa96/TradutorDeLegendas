# Script de automacao de build e empacotamento Windows (.NET 9 Single-File + CLI Native AOT + Inno Setup 6)
[CmdletBinding()]
param(
    [switch]$ComInstalador,
    [switch]$PularTestes,
    [string]$Versao = ""
)

$ErrorActionPreference = "Stop"
$RaizRepo = Split-Path -Parent $PSScriptRoot
$PastaDist = Join-Path $RaizRepo "dist"
$PastaApp = Join-Path $PastaDist "TradutorLegendas"
$StagingCli = Join-Path $RaizRepo "artifacts\staging-cli"

function Obter-VersaoProjeto {
    $arquivoVersao = Join-Path $RaizRepo "src\Tdl.Domain\Versioning\InfoVersao.cs"
    $conteudo = Get-Content -Path $arquivoVersao -Raw -Encoding UTF8
    if ($conteudo -match 'public const string Numero\s*=\s*"([^"]+)"') {
        return $Matches[1].Trim()
    }
    throw "Nao foi possivel extrair InfoVersao.Numero de $arquivoVersao"
}

function Localizar-Iscc {
    $cmd = Get-Command iscc -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $candidatos = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    foreach ($c in $candidatos) {
        if ($c -and (Test-Path $c)) { return $c }
    }
    return $null
}

function Gravar-Sha256Sums {
    param([string[]]$Artefatos)
    $unicos = $Artefatos | Where-Object { $_ -and (Test-Path $_) } | Sort-Object { Split-Path -Leaf $_ } -Unique
    $linhas = foreach ($arq in $unicos) {
        $hash = (Get-FileHash -Path $arq -Algorithm SHA256).Hash.ToLowerInvariant()
        $nome = Split-Path -Leaf $arq
        "$hash  $nome"
    }
    $caminhoSums = Join-Path $PastaDist "SHA256SUMS.txt"
    $utf8SemBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllLines($caminhoSums, $linhas, $utf8SemBom)
    return $caminhoSums
}

$Ver = if ([string]::IsNullOrWhiteSpace($Versao)) { Obter-VersaoProjeto } else { $Versao.Trim().TrimStart('v', 'V') }
Write-Host "[BUILD] Tradutor de Legendas v$Ver (.NET 9 Desktop + CLI Native AOT)"

if (-not $PularTestes) {
    Write-Host "[BUILD] Executando testes automatizados..."
    $env:DOTNET_ROLL_FORWARD = "Major"
    dotnet build (Join-Path $RaizRepo "TradutorLegendas.sln") -c Release -m:1 -warnaserror
    if ($LASTEXITCODE -ne 0) { throw "Falha no build Release da solucao." }
    dotnet test (Join-Path $RaizRepo "TradutorLegendas.sln") -c Release --no-build -m:1
    if ($LASTEXITCODE -ne 0) { throw "Falha nos testes automatizados." }
}

# Limpeza controlada do staging e da pasta alvo
foreach ($p in @($PastaApp, $StagingCli)) {
    if (Test-Path $p) { Remove-Item -Path $p -Recurse -Force }
}
New-Item -ItemType Directory -Force -Path $PastaApp | Out-Null
New-Item -ItemType Directory -Force -Path $StagingCli | Out-Null

# 1. Publicar Tdl.Cli (Native AOT)
Write-Host "[BUILD] Publicando TradutorLegendas.Cli.exe (Native AOT)..."
dotnet publish (Join-Path $RaizRepo "src\Tdl.Cli\Tdl.Cli.csproj") -c Release -r win-x64 -m:1 `
    -p:DebugType=none -p:DebugSymbols=false -o $StagingCli
if ($LASTEXITCODE -ne 0) { throw "Falha ao publicar Tdl.Cli (Native AOT)." }

# 2. Publicar Tdl.Desktop (Single-File Self-Contained)
Write-Host "[BUILD] Publicando TradutorLegendas.exe (Avalonia UI Single-File)..."
dotnet publish (Join-Path $RaizRepo "src\Tdl.Desktop\Tdl.Desktop.csproj") -c Release -r win-x64 `
    --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none -p:DebugSymbols=false -m:1 -o $PastaApp
if ($LASTEXITCODE -ne 0) { throw "Falha ao publicar Tdl.Desktop." }

# 3. Integrar CLI Native AOT e dependencias nativas necessarias
Copy-Item -Path (Join-Path $StagingCli "TradutorLegendas.Cli.exe") -Destination $PastaApp -Force
$eSqliteCli = Join-Path $StagingCli "e_sqlite3.dll"
if ((Test-Path $eSqliteCli) -and -not (Test-Path (Join-Path $PastaApp "e_sqlite3.dll"))) {
    Copy-Item -Path $eSqliteCli -Destination $PastaApp -Force
}

# 4. Montar estrutura auxiliar (LICENSES, locales, glossarios, .env.example, bin/LEIA-ME.txt)
$PastaLic = Join-Path $PastaApp "LICENSES"
New-Item -ItemType Directory -Force -Path $PastaLic | Out-Null
$LicOrigem = Join-Path $RaizRepo "LICENSES"
if (Test-Path $LicOrigem) {
    Copy-Item -Path (Join-Path $LicOrigem "*") -Destination $PastaLic -Recurse -Force
}
$LicenseRaiz = Join-Path $RaizRepo "LICENSE"
if (Test-Path $LicenseRaiz) {
    Copy-Item -Path $LicenseRaiz -Destination (Join-Path $PastaLic "MIT-TradutorDeLegendas.txt") -Force
}
$ThirdParty = Join-Path $RaizRepo "THIRD_PARTY_NOTICES.md"
if (Test-Path $ThirdParty) {
    Copy-Item -Path $ThirdParty -Destination (Join-Path $PastaLic "THIRD_PARTY_NOTICES.md") -Force
}

$PastaLocales = Join-Path $PastaApp "locales"
New-Item -ItemType Directory -Force -Path $PastaLocales | Out-Null
Copy-Item -Path (Join-Path $RaizRepo "src\Tdl.Presentation\Locales\*.json") -Destination $PastaLocales -Force

foreach ($arqAux in @("glossario.txt", ".env.example")) {
    $origAux = Join-Path $RaizRepo $arqAux
    if (Test-Path $origAux) {
        Copy-Item -Path $origAux -Destination (Join-Path $PastaApp $arqAux) -Force
    }
}

$PastaGlossOrigem = Join-Path $RaizRepo "glossarios"
$PastaGlossDest = Join-Path $PastaApp "glossarios"
New-Item -ItemType Directory -Force -Path $PastaGlossDest | Out-Null
$LeiaMeGloss = Join-Path $PastaGlossOrigem "LEIA_ME.txt"
if (Test-Path $LeiaMeGloss) {
    Copy-Item -Path $LeiaMeGloss -Destination (Join-Path $PastaGlossDest "LEIA_ME.txt") -Force
}

$PastaBin = Join-Path $PastaApp "bin"
New-Item -ItemType Directory -Force -Path $PastaBin | Out-Null
$LeiaMeBin = @"
Tradutor de Legendas - Pasta de Ferramentas Auxiliares (Sidecar)
================================================================

De acordo com os termos da GPLv2/LGPL (Mera Agregacao),
nenhum utilitario externo (MKVToolNix, FFmpeg, Whisperfile, Runtime GPU)
e embutido dentro do executavel TradutorLegendas.exe.

Esta pasta 'bin/' armazena de forma independente modelos e runtimes
baixados sob demanda pelo usuario, preservados entre atualizacoes.
"@
$utf8SemBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $PastaBin "LEIA-ME.txt"), $LeiaMeBin, $utf8SemBom)

# 5. Higienizacao estrita (zero segredos, simbolos ou dados locais)
Get-ChildItem -Path $PastaApp -Recurse -Force | Where-Object {
    -not $_.PSIsContainer -and (
        $_.Name -in @(".env", ".env.local", "preferencias.json") -or
        $_.Extension -in @(".pdb", ".xml", ".db", ".db-wal", ".db-shm", ".db-journal", ".log", ".bak")
    )
} | Remove-Item -Force

foreach ($pastaProibida in @("logs", "mkvtoolnix")) {
    $alvoProibido = Join-Path $PastaApp $pastaProibida
    if (Test-Path $alvoProibido) { Remove-Item -Path $alvoProibido -Recurse -Force }
}

# 6. Auditoria GPLv2: bloquear qualquer binario externo embutido
$BinariosGpl = Get-ChildItem -Path $PastaApp -Recurse -File | Where-Object {
    $_.Name -match '^(mkvmerge|mkvextract|ffmpeg|ffprobe|whisper)' -or $_.Extension -ieq '.llamafile'
}
if ($BinariosGpl) {
    $lista = ($BinariosGpl | Select-Object -ExpandProperty Name) -join ", "
    throw "Violacao de conformidade GPLv2 detectada em dist/: $lista"
}

# Limpar staging temporario
if (Test-Path $StagingCli) { Remove-Item -Path $StagingCli -Recurse -Force }
$PastaArtifacts = Join-Path $RaizRepo "artifacts"
if ((Test-Path $PastaArtifacts) -and -not (Get-ChildItem -Path $PastaArtifacts)) {
    Remove-Item -Path $PastaArtifacts -Force
}

# 7. Empacotar ZIP portatil com separadores '/'
$CaminhoZip = Join-Path $PastaDist "TradutorLegendas-v$Ver-win64.zip"
if (Test-Path $CaminhoZip) { Remove-Item -Path $CaminhoZip -Force }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open($CaminhoZip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    $baseLen = $PastaApp.TrimEnd('\', '/').Length + 1
    Get-ChildItem -Path $PastaApp -Recurse -File | Sort-Object FullName | ForEach-Object {
        $rel = $_.FullName.Substring($baseLen).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, $_.FullName, "TradutorLegendas/$rel", [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}
finally {
    $zip.Dispose()
}
Write-Host "[BUILD] Pacote portatil gerado: $CaminhoZip"

$ArtefatosManifesto = @($CaminhoZip)

# 8. Compilar instalador Inno Setup 6 (opcional)
if ($ComInstalador) {
    $iscc = Localizar-Iscc
    if (-not $iscc) { throw "ISCC.exe (Inno Setup 6) nao encontrado." }

    $SetupPath = Join-Path $PastaDist "TradutorLegendas-v$Ver-Setup.exe"
    if (Test-Path $SetupPath) { Remove-Item -Path $SetupPath -Force }

    $iss = Join-Path $RaizRepo "packaging\tradutor_setup.iss"
    $argsIscc = @("/DAppVersion=$Ver", "/DSourceDir=$PastaApp", "/DOutputDir=$PastaDist")
    $icone = Join-Path $RaizRepo "assets\tradutor.ico"
    if (Test-Path $icone) { $argsIscc += "/DSetupIcon=$icone" }
    $argsIscc += $iss

    Write-Host "[BUILD] Compilando instalador Inno Setup 6..."
    & $iscc @argsIscc
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $SetupPath)) {
        throw "Falha ao compilar instalador Inno Setup."
    }
    Write-Host "[BUILD] Instalador gerado: $SetupPath"
    $ArtefatosManifesto += $SetupPath
}

$VulkanZip = Join-Path $PastaDist "whisper-vulkan-win-x64.zip"
if (Test-Path $VulkanZip) { $ArtefatosManifesto += $VulkanZip }

$SumsPath = Gravar-Sha256Sums -Artefatos $ArtefatosManifesto
Write-Host "[BUILD] Manifesto SHA-256 gravado em: $SumsPath"
Write-Host "[BUILD] Empacotamento concluido com sucesso!"
