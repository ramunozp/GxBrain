<#
.SYNOPSIS
    Incrementa el build number (z) en GxBrain.props y compila GxBrain.
    Ejecutar en lugar de: dotnet build GxBrain.Nexus.Plugin.csproj -c Debug
.EXAMPLE
    .\Build-GxBrain.ps1              # Debug (default) — compila y copia a DEPLOY
    .\Build-GxBrain.ps1 -Config Release  # Release + backup automático
    .\Build-GxBrain.ps1 -DoBackup        # Debug + backup explícito
#>
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Config = 'Debug',

    [switch]$DoBackup,

    [switch]$WithPdb
)

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$propsFile = Join-Path $scriptDir "GxBrain.props"

$propsContent = Get-Content $propsFile -Raw
if ($propsContent -match '<GxBrainBuild>(\d+)</GxBrainBuild>') {
    $currentBuild = [int]$matches[1]
} else {
    $currentBuild = 0
}
$nextBuild = $currentBuild + 1

$propsContent = $propsContent -replace '<GxBrainBuild>\d+</GxBrainBuild>', "<GxBrainBuild>$nextBuild</GxBrainBuild>"
$propsContent | Set-Content -Path $propsFile -Encoding UTF8 -NoNewline

Write-Host "Build: $nextBuild | Config: $Config" -ForegroundColor Cyan

$projPath = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Plugin\GxBrain.Nexus.Plugin.csproj"

Write-Progress -Activity "Compilando GxBrain" -Status "Iniciando build $nextBuild" -PercentComplete 0

dotnet build $projPath -c $Config
$buildOk = $LASTEXITCODE -eq 0

Write-Progress -Activity "Compilando GxBrain" -Completed

if (-not $buildOk) {
    Write-Host ""
    Write-Host "BUILD FALLIDO -- deploy omitido." -ForegroundColor Red
    exit 1
}

$dllPath = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Plugin\bin\$Config\net48\GxBrain.dll"
$version = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($dllPath).FileVersion

Write-Host ""
Write-Host "Version DLL: $version" -ForegroundColor Green

$srcBin = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Plugin\bin\$Config\net48"
$dstDeploy = Join-Path $scriptDir "DEPLOY\GxBrain"
$dstRootDeploy = Join-Path $scriptDir "DEPLOY"

$opencodeJson    = Join-Path $scriptDir "opencode.json"
$diagnosticJson  = Join-Path $scriptDir "diagnostic.json"

Write-Host "Preparando DEPLOY..." -ForegroundColor DarkCyan
$deployRoot = Join-Path $scriptDir "DEPLOY"
if (Test-Path $deployRoot) {
    $item = Get-Item $deployRoot -ErrorAction SilentlyContinue
    if ($item -and -not $item.PSIsContainer) {
        Remove-Item $deployRoot -Force
        New-Item -ItemType Directory -Path $deployRoot -Force | Out-Null
    }
} else {
    New-Item -ItemType Directory -Path $deployRoot -Force | Out-Null
}
if (Test-Path $dstDeploy) {
    $item = Get-Item $dstDeploy -ErrorAction SilentlyContinue
    if ($item -and -not $item.PSIsContainer) {
        Remove-Item $dstDeploy -Force
        New-Item -ItemType Directory -Path $dstDeploy -Force | Out-Null
    }
} else {
    New-Item -ItemType Directory -Path $dstDeploy -Force | Out-Null
}

Write-Host "Copiando a DEPLOY..." -ForegroundColor DarkCyan
$ownDlls = @(
    "GxBrain.Core.dll",
    "GxBrain.Logging.dll",
    "GxBrain.Memory.dll",
    "GxBrain.Cortex.dll",
    "GxBrain.Sentinel.Refiner.dll",
    "GxBrain.Nexus.Tools.dll",
    "GxBrain.Nexus.Panel.dll",
    "NLog.dll",
    "Newtonsoft.Json.dll",
    "DiffPlex.dll",
    "DiffPlex.Wpf.dll"
)
foreach ($dll in $ownDlls) {
    $src = Join-Path $srcBin $dll
    if (Test-Path $src) {
        Copy-Item -LiteralPath $src -Destination $dstDeploy -Force
    }
}
$nlogConfig = Join-Path $srcBin "NLog.config"
if (Test-Path $nlogConfig) { Copy-Item -LiteralPath $nlogConfig -Destination $dstDeploy -Force }
# PDBs NO se copian al deploy (símbolos de debug — ensucian la carpeta de la KB).
# Usar -WithPdb para incluirlos puntualmente al depurar.
if ($Config -eq 'Debug' -and $WithPdb) {
    Get-ChildItem -Path $srcBin -Filter "*.pdb" | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $dstDeploy -Force
    }
} else {
    # Limpiar pdbs que hayan quedado de builds previos
    Get-ChildItem -Path $dstDeploy -Filter "*.pdb" -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
}
if (Test-Path $opencodeJson)   { Copy-Item -LiteralPath $opencodeJson   -Destination $dstDeploy -Force }
if (Test-Path $diagnosticJson) { Copy-Item -LiteralPath $diagnosticJson -Destination $dstDeploy -Force }
$knowledgeSrc = Join-Path $scriptDir "knowledge"
if (Test-Path $knowledgeSrc) {
    $knowledgeDst = $dstDeploy

    # Poda huérfanos (carpetas Y archivos sueltos): el copiado de abajo solo SOBRESCRIBE lo que
    # existe en la fuente, nunca borra lo que sobra en destino — si algo de knowledge/ se elimina
    # de la fuente (carpeta entera como mermaid-validator/, o un archivo suelto dentro de una
    # carpeta que sigue viva, como viewer/mermaid.min.js o rag/mermaid-syntax-rag.md al migrar a
    # D2 el 2026-07-15), quedaba vivo en DEPLOY para siempre. Se recorren solo las carpetas de
    # esta lista conocida (nunca fuera de knowledge/) y se borra cualquier archivo/carpeta que ya
    # no tenga equivalente en la fuente.
    $knownKnowledgeFolders = @('viewer','rag','skill','standards','structure','templates','d2-validator','mermaid-validator')
    foreach ($folderName in $knownKnowledgeFolders) {
        $dstFolder = Join-Path $knowledgeDst $folderName
        if (-not (Test-Path $dstFolder)) { continue }
        $srcFolder = Join-Path $knowledgeSrc $folderName
        if (-not (Test-Path $srcFolder)) {
            Remove-Item -Path $dstFolder -Recurse -Force
            Write-Host "DEPLOY: carpeta huérfana eliminada ($folderName)." -ForegroundColor Yellow
            continue
        }
        Get-ChildItem -Path $dstFolder -Recurse -File | ForEach-Object {
            $rel = $_.FullName.Substring($dstFolder.Length)
            if (-not (Test-Path (Join-Path $srcFolder $rel))) {
                Remove-Item -Path $_.FullName -Force
                Write-Host "DEPLOY: archivo huérfano eliminado ($folderName$rel)." -ForegroundColor Yellow
            }
        }
    }

    Get-ChildItem -Path $knowledgeSrc -Recurse -File | ForEach-Object {
        $relPath = $_.FullName.Substring($knowledgeSrc.Length)
        $destFile = Join-Path $knowledgeDst $relPath
        $destDir = Split-Path -Parent $destFile
        if (-not (Test-Path $destDir)) { New-Item -ItemType Directory -Path $destDir -Force | Out-Null }
        Copy-Item -LiteralPath $_.FullName -Destination $destFile -Force
    }
    Write-Host "Knowledge copiado." -ForegroundColor DarkCyan
}
Copy-Item -LiteralPath (Join-Path $srcBin "GxBrain.dll") -Destination $dstRootDeploy -Force
$packageFile = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Plugin\GxBrain.package"
if (Test-Path $packageFile) { Copy-Item -LiteralPath $packageFile -Destination $dstRootDeploy -Force }
Write-Host "DEPLOY actualizado." -ForegroundColor Green

if ($Config -eq 'Release' -or $DoBackup) {
    $backupScript = Join-Path $scriptDir "Backup-Plugins.ps1"
    if (Test-Path $backupScript) {
        Write-Host "Ejecutando backup..." -ForegroundColor DarkCyan
        $comment = "Build $nextBuild"
        & $backupScript -Comment $comment
    }
}
