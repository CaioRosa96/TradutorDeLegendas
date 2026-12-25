# Gerador de notas da GitHub Release em PT-BR a partir do CHANGELOG.md (zero emojis)
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Versao,
    [string]$Changelog = "CHANGELOG.md",
    [string]$Saida = ""
)

$ErrorActionPreference = "Stop"
$Ver = $Versao.Trim().TrimStart('v', 'V')

function Extrair-SecaoChangelog {
    param([string]$Texto, [string]$VersaoAlvo)
    if ([string]::IsNullOrWhiteSpace($Texto) -or [string]::IsNullOrWhiteSpace($VersaoAlvo)) {
        return ""
    }

    $linhas = $Texto -split "\r?\n"
    $capturando = $false
    $coletadas = New-Object System.Collections.Generic.List[string]

    foreach ($linha in $linhas) {
        if ($linha.Trim() -match '^##\s+\[([^\]]+)\]') {
            $verCabecalho = $Matches[1].Trim().TrimStart('v', 'V')
            if ($capturando) { break }
            if ($verCabecalho -eq $VersaoAlvo) { $capturando = $true }
            continue
        }
        if ($capturando) { $coletadas.Add($linha) }
    }

    while ($coletadas.Count -gt 0 -and ([string]::IsNullOrWhiteSpace($coletadas[$coletadas.Count - 1]) -or $coletadas[$coletadas.Count - 1].Trim() -eq "---")) {
        $coletadas.RemoveAt($coletadas.Count - 1)
    }
    while ($coletadas.Count -gt 0 -and [string]::IsNullOrWhiteSpace($coletadas[0])) {
        $coletadas.RemoveAt(0)
    }

    return ($coletadas -join "`n").Trim()
}

$conteudoChangelog = if (Test-Path $Changelog) { Get-Content -Path $Changelog -Raw -Encoding UTF8 } else { "" }
$secao = Extrair-SecaoChangelog -Texto $conteudoChangelog -VersaoAlvo $Ver

$corpoNotas = if ([string]::IsNullOrWhiteSpace($secao)) {
    "### Novidades da v$Ver`n- Atualizacao de manutencao e melhorias gerais no Tradutor de Legendas."
} else {
    $secao
}

$nomeSetup = "TradutorLegendas-v$Ver-Setup.exe"
$nomeZip = "TradutorLegendas-v$Ver-win64.zip"

$blocoInstalacao = @"
### Como Instalar ou Atualizar

- **Instalador Windows (Recomendado):** baixe e execute ``$nomeSetup`` (instala por usuario em ``%LocalAppData%\Programs\TradutorLegendas`` sem exigir administrador e preserva ``.env``, ``preferencias.json``, ``cache_traducoes.db*``, ``glossarios/`` e ``bin/`` em upgrades).
- **Versao Portatil:** baixe e extraia ``$nomeZip`` em uma pasta com permissao de escrita e execute ``TradutorLegendas.exe``.
- **Verificacao de Integridade (``SHA256SUMS.txt``):** opcionalmente confira o hash no PowerShell:
  ``````powershell
  Get-FileHash .\$nomeSetup -Algorithm SHA256
  Get-FileHash .\$nomeZip -Algorithm SHA256
  ``````
- **Aviso do Windows SmartScreen:** por nao possuir certificado pago de assinatura digital, o Windows pode exibir um aviso na primeira execucao; clique em **Mais informacoes -> Executar assim mesmo** se desejar prosseguir.
"@

$resultado = ($corpoNotas + "`n`n---`n`n" + $blocoInstalacao).Trim() + "`n"

if (-not [string]::IsNullOrWhiteSpace($Saida)) {
    $dirPai = Split-Path -Parent ([System.IO.Path]::GetFullPath($Saida))
    if ($dirPai -and -not (Test-Path $dirPai)) {
        New-Item -ItemType Directory -Force -Path $dirPai | Out-Null
    }
    $utf8SemBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Saida, $resultado, $utf8SemBom)
} else {
    Write-Output $resultado
}
