<#
.SYNOPSIS
    Incrementa el build number (z) en GxBrain.props y compila GxBrain.
    Ejecutar en lugar de: dotnet build GxBrain.Nexus.Plugin.csproj -c Debug
.EXAMPLE
    .\Build-GxBrain.ps1              # Debug (default) — compila y copia a DEPLOY
    .\Build-GxBrain.ps1 -Config Release  # Release + backup automático
    .\Build-GxBrain.ps1 -DoBackup        # Debug + backup explícito
    .\Build-GxBrain.ps1 -Config Release -Gx 16  # GeneXus 16: compila contra C:\GeneXus\16 (o GX16_PROGRAM_DIR) y despliega a DEPLOY-GX16
    .\Build-GxBrain.ps1 -Gx Ambas        # GX16 y GX18 con el MISMO build number (un solo incremento)
#>
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Config = 'Debug',

    [switch]$DoBackup,

    [switch]$WithPdb,

    # Versión de GeneXus destino. 16 = SDK de la instalación de GX16, salida en bin\gx16 y obj\gx16, deploy en DEPLOY-GX16.
    # Ambas = un solo incremento del build number y compila GX16 y GX18 con ese mismo número.
    [ValidateSet('18', '16', 'Ambas')]
    [string]$Gx = '18',

    # Uso interno de -Gx Ambas: compila sin incrementar el build number.
    [switch]$NoBump
)

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$propsFile = Join-Path $scriptDir "GxBrain.props"

$propsContent = Get-Content $propsFile -Raw -Encoding UTF8
if ($propsContent -match '<GxBrainBuild>(\d+)</GxBrainBuild>') {
    $currentBuild = [int]$matches[1]
} else {
    $currentBuild = 0
}
if ($NoBump) {
    $nextBuild = $currentBuild
} else {
    $nextBuild = $currentBuild + 1
    $propsContent = $propsContent -replace '<GxBrainBuild>\d+</GxBrainBuild>', "<GxBrainBuild>$nextBuild</GxBrainBuild>"
    $propsContent | Set-Content -Path $propsFile -Encoding UTF8 -NoNewline
}

if ($Gx -eq 'Ambas') {
    # Un solo número para las dos versiones: ya se incrementó arriba; cada compilación corre sin incrementar.
    Write-Host "Build: $nextBuild | Config: $Config | GeneXus: 16 y 18" -ForegroundColor Cyan
    foreach ($v in @('16', '18')) {
        & $MyInvocation.MyCommand.Path -Config $Config -Gx $v -NoBump -WithPdb:$WithPdb
        if ($LASTEXITCODE -ne 0) { Write-Host "BUILD FALLIDO en GeneXus $v." -ForegroundColor Red; exit 1 }
    }
    if ($Config -eq 'Release' -or $DoBackup) {
        $backupScript = Join-Path $scriptDir "Backup-Plugins.ps1"
        if (Test-Path $backupScript) { & $backupScript -Comment "Build $nextBuild" }
    }
    exit 0
}

Write-Host "Build: $nextBuild | Config: $Config | GeneXus: $Gx" -ForegroundColor Cyan

# GX16 compila en carpetas propias (bin\gx16, obj\gx16) para no mezclar binarios con GX18. Queda dentro de obj\ (excluido
# del glob de fuentes); el restore (obj\project.assets.json) se rehace en cada build al cambiar de versión.
$gxArgs = @()
$binRel = "bin\$Config\net48"
$deployName = "DEPLOY"
if ($Gx -eq '16') {
    $gxArgs = @("-p:GxTarget=16", "-p:BaseOutputPath=bin\gx16\", "-p:IntermediateOutputPath=obj\gx16\$Config\")
    $binRel = "bin\gx16\$Config\net48"
    $deployName = "DEPLOY-GX16"
}

$projPath = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Plugin\GxBrain.Nexus.Plugin.csproj"

Write-Progress -Activity "Compilando GxBrain" -Status "Iniciando build $nextBuild" -PercentComplete 0

dotnet build $projPath -c $Config @gxArgs
$buildOk = $LASTEXITCODE -eq 0

Write-Progress -Activity "Compilando GxBrain" -Completed

if (-not $buildOk) {
    Write-Host ""
    Write-Host "BUILD FALLIDO -- deploy omitido." -ForegroundColor Red
    exit 1
}

$dllPath = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Plugin\$binRel\GxBrain.dll"
$version = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($dllPath).FileVersion

Write-Host ""
Write-Host "Version DLL: $version" -ForegroundColor Green

$srcBin = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Plugin\$binRel"
$dstDeploy = Join-Path $scriptDir "$deployName\GxBrain"
$dstRootDeploy = Join-Path $scriptDir $deployName

$opencodeJson    = Join-Path $scriptDir "opencode.json"
$diagnosticJson  = Join-Path $scriptDir "diagnostic.json"

Write-Host "Preparando DEPLOY..." -ForegroundColor DarkCyan
$deployRoot = Join-Path $scriptDir $deployName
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
# Master page base de create_masterpage. Solo GX18: en GX16 la tool esta deshabilitada (usa el Design System Unanimo).
$masterXpz = Join-Path $scriptDir "resources\GxBrain_MP.xpz"
if ($Gx -ne '16' -and (Test-Path $masterXpz)) { Copy-Item -LiteralPath $masterXpz -Destination $dstDeploy -Force }
# GxBrain.Connect.exe: consola de configuracion y login por terminal (config, login, logout) y conexion de opencode.
# No depende del SDK de GeneXus: el mismo exe sirve para GX16 y GX18. Usa el Newtonsoft.Json del deploy.
$connectProj = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Connect\GxBrain.Nexus.Connect.csproj"
dotnet build $connectProj -c $Config -v q -nologo
if ($LASTEXITCODE -ne 0) {
    Write-Host "BUILD FALLIDO (GxBrain.Connect) -- deploy incompleto." -ForegroundColor Red
    exit 1
}
$connectBin = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Connect\bin\$Config\net48"
foreach ($f in @("GxBrain.Connect.exe", "GxBrain.Connect.exe.config")) {
    $p = Join-Path $connectBin $f
    if (Test-Path $p) { Copy-Item -LiteralPath $p -Destination $dstDeploy -Force }
}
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
$packageName = if ($Gx -eq '16') { "GxBrain.gx16.package" } else { "GxBrain.package" }
$packageFile = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Plugin\$packageName"
if (Test-Path $packageFile) { Copy-Item -LiteralPath $packageFile -Destination (Join-Path $dstRootDeploy "GxBrain.package") -Force }
Write-Host "DEPLOY actualizado." -ForegroundColor Green

if (-not $NoBump -and ($Config -eq 'Release' -or $DoBackup)) {
    $backupScript = Join-Path $scriptDir "Backup-Plugins.ps1"
    if (Test-Path $backupScript) {
        Write-Host "Ejecutando backup..." -ForegroundColor DarkCyan
        $comment = "Build $nextBuild"
        & $backupScript -Comment $comment
    }
}
