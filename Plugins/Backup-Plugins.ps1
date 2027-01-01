<#
.SYNOPSIS
    Respalda la carpeta Plugins\ completa + archivos .md del proyecto en la ruta
    configurada por GXBRAIN_BACKUP_ROOT (variable de entorno o archivo .env).
.PARAMETER Comment
    Comentario descriptivo del respaldo. Si se omite se usa texto generico.
.EXAMPLE
    .\Backup-Plugins.ps1 -Comment "Fix DiffBuilder + consolidation"
    .\Backup-Plugins.ps1
.NOTES
    La ruta de destino del backup NO esta hardcodeada: se toma de la variable de
    entorno GXBRAIN_BACKUP_ROOT, o si no existe, de la clave GXBRAIN_BACKUP_ROOT
    en un archivo ".env" en la raiz del repo (ver ".env.example"). Sin ninguna
    de las dos, el script falla con un mensaje explicando como configurarla.
#>
param(
    [string]$Comment = "Respaldo sin comentario"
)

$ErrorActionPreference = "Stop"

$scriptDir   = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectRoot = Split-Path -Parent $scriptDir

$backupRoot = $env:GXBRAIN_BACKUP_ROOT
if (-not $backupRoot) {
    $envFile = Join-Path $projectRoot ".env"
    if (Test-Path $envFile) {
        $envVars = @{}
        Get-Content $envFile | ForEach-Object {
            $line = $_.Trim()
            if ($line -and -not $line.StartsWith('#') -and $line.Contains('=')) {
                $key, $value = $line.Split('=', 2)
                $envVars[$key.Trim()] = $value.Trim()
            }
        }
        $backupRoot = $envVars['GXBRAIN_BACKUP_ROOT']
    }
}

if (-not $backupRoot) {
    Write-Error "GXBRAIN_BACKUP_ROOT no esta configurada. Definela como variable de entorno o copia .env.example a .env en la raiz del repo y ajusta la ruta."
    exit 1
}

$backupDir   = Join-Path $backupRoot "backup"
$logFile     = Join-Path $backupRoot "backup_log.md"
$timestamp   = Get-Date -Format "yyyyMMdd_HHmmss"
$backupName  = "GxBrain_$timestamp"
$zipPath     = Join-Path $backupDir "$backupName.zip"
$dateTime    = Get-Date -Format "yyyy-MM-dd HH:mm:ss"

if (-not (Test-Path $scriptDir)) {
    Write-Error "No se encontro la carpeta Plugins\ en: $scriptDir"
    exit 1
}

if (-not (Test-Path $backupRoot)) {
    New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
}
if (-not (Test-Path $backupDir)) {
    New-Item -ItemType Directory -Path $backupDir | Out-Null
}

# Temporal dentro del proyecto (V3.1\tmp), no en AppData. No queda dentro de Plugins\, que es lo que se copia.
$tempDir = Join-Path $projectRoot "tmp\GxBrain_Backup_$timestamp"
if (Test-Path $tempDir) {
    Remove-Item $tempDir -Recurse -Force
}
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

Write-Progress -Activity "Creando respaldo GxBrain V3.1" -Status "Preparando archivos..." -PercentComplete 5

$rootMdFiles = Get-ChildItem -Path $projectRoot -File | Where-Object {
    $_.Extension -eq '.md'
}

$copyCount = 0

Write-Progress -Activity "Creando respaldo GxBrain V3.1" -Status "Copiando archivos .md del proyecto" -PercentComplete 10
foreach ($file in $rootMdFiles) {
    Copy-Item $file.FullName -Destination $tempDir -Force
    $copyCount++
}
Write-Host "Copiados $copyCount archivos .md del proyecto"

Write-Progress -Activity "Creando respaldo GxBrain V3.1" -Status "Copiando carpeta Plugins\" -PercentComplete 30
Copy-Item $scriptDir "$tempDir\Plugins" -Recurse -Force

Write-Progress -Activity "Creando respaldo GxBrain V3.1" -Status "Archivos copiados" -PercentComplete 50

if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}

Write-Progress -Activity "Creando respaldo GxBrain V3.1" -Status "Comprimiendo ZIP..." -PercentComplete 55
Compress-Archive -Path "$tempDir\*" -DestinationPath $zipPath -CompressionLevel Optimal

Remove-Item $tempDir -Recurse -Force

if (-not (Test-Path $zipPath)) {
Write-Progress -Activity "Creando respaldo GxBrain V3.1" -Completed
    Write-Error "El archivo ZIP no fue creado correctamente."
    exit 1
}

$zipSize = [math]::Round((Get-Item $zipPath).Length / 1KB, 1)

Write-Progress -Activity "Creando respaldo GxBrain V3.1" -Status "Actualizando bitacora..." -PercentComplete 90

if (-not (Test-Path $logFile)) {
    $tableRow = "| 1 | $dateTime | $backupName.zip | $zipSize | $Comment |"
    $content = @"
# Bitacora de Respaldos - GxBrain V3.1

| # | Fecha/Hora | ZIP | Tamaño (KB) | Comentario |
|---|---|---|---|---|---|
$tableRow
"@
    $content | Set-Content -Path $logFile -Encoding UTF8
} else {
    $existingRows = @(Get-Content $logFile | Where-Object { $_ -match '^\|\s*\d+\s*\|' })
    $nextNum = $existingRows.Count + 1
    $tableRow = "| $nextNum | $dateTime | $backupName.zip | $zipSize | $Comment |"
    Add-Content -Path $logFile -Value $tableRow -Encoding UTF8
}

Write-Progress -Activity "Creando respaldo GxBrain V3.1" -Completed

Write-Host "ZIP creado: $($backupName).zip ($zipSize KB)" -ForegroundColor Green
Write-Host "Bitacora actualizada: backup_log.md" -ForegroundColor Gray
