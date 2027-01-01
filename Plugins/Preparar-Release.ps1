<#
.SYNOPSIS
    Prepara los archivos de una Release de GxBrain. No publica, no usa git y no compila.
.DESCRIPTION
    Toma lo ya compilado en DEPLOY (GX18) y DEPLOY-GX16, crea los dos zip del contrato de actualización
    (sin .pdb), guarda sus SHA-256 y escribe notas.md con la sección de la versión en CHANGELOG.md.
.EXAMPLE
    .\Preparar-Release.ps1 -EtiquetaAnterior GxBrain_0.1.0.1853
.EXAMPLE
    .\Preparar-Release.ps1 -EtiquetaAnterior GxBrain_0.1.0.1853 -ActualizarReadme
#>
param(
    [string]$Salida,

    # Etiqueta de la Release anterior, para el enlace «Ver todos los cambios».
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^GxBrain_\d+\.\d+\.\d+\.\d+$')]
    [string]$EtiquetaAnterior,

    # Reescribe en README.md solo lo que hay entre los marcadores de versiones.
    [switch]$ActualizarReadme
)

$ErrorActionPreference = 'Stop'

$scriptDir   = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectRoot = Split-Path -Parent $scriptDir
$repo        = 'https://github.com/ramunozp/GxBrain'
$utf8        = New-Object System.Text.UTF8Encoding($false)
$changelog   = Join-Path $projectRoot 'CHANGELOG.md'
$readme      = Join-Path $projectRoot 'README.md'

# --- 1. Versión y contenido de los dos despliegues ---
$deploys = [ordered]@{ 'GX16' = 'DEPLOY-GX16'; 'GX18' = 'DEPLOY' }
$versiones = @{}
foreach ($gx in $deploys.Keys) {
    $dir = Join-Path $scriptDir $deploys[$gx]
    foreach ($item in @('GxBrain.dll', 'GxBrain.package', 'GxBrain', 'GxBrain\GxBrain.Connect.exe', 'GxBrain\GxBrain.Nexus.Tools.dll', 'GxBrain\knowledge_catalog.json')) {
        $path = Join-Path $dir $item
        if (-not (Test-Path -LiteralPath $path)) { throw "Falta $path. Compila antes las dos versiones." }
    }
    $versiones[$gx] = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $dir 'GxBrain.dll')).FileVersion
    if (-not $versiones[$gx]) { throw "GxBrain.dll de $gx no informa su versión." }
}
if ($versiones['GX16'] -ne $versiones['GX18']) {
    throw "Las versiones difieren: GX16=$($versiones['GX16']), GX18=$($versiones['GX18']). Compila las dos con el mismo número."
}
$version  = $versiones['GX18']
$etiqueta = "GxBrain_$version"
if ($etiqueta -eq $EtiquetaAnterior) { throw "La etiqueta anterior es igual a la de esta versión ($etiqueta)." }

# --- 2. Sección de la versión en CHANGELOG.md (antes de crear nada) ---
$lineas = [System.IO.File]::ReadAllLines($changelog, $utf8)
$patron = '^## ' + [regex]::Escape($version) + ' - \d{4}-\d{2}-\d{2}\s*$'
$inicio = -1
for ($i = 0; $i -lt $lineas.Count; $i++) { if ($lineas[$i] -match $patron) { $inicio = $i; break } }
if ($inicio -lt 0) { throw "CHANGELOG.md no tiene la sección '## $version - AAAA-MM-DD'. Renombra «Sin publicar» antes de preparar la Release." }
$fin = $inicio + 1
while ($fin -lt $lineas.Count -and $lineas[$fin] -notmatch '^## ') { $fin++ }
$seccion = ($lineas[$inicio..($fin - 1)] -join "`n").TrimEnd()
$enlaceCambios = "[Ver todos los cambios]($repo/compare/$EtiquetaAnterior...$etiqueta)"

# --- 3. Zips ---
if (-not $Salida) { $Salida = Join-Path $projectRoot "tmp\release\$version" }
$Salida = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Salida)
New-Item -ItemType Directory -Path $Salida -Force | Out-Null

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$hashes = @()
$zips = @()
foreach ($gx in $deploys.Keys) {
    $dir = (Get-Item -LiteralPath (Join-Path $scriptDir $deploys[$gx])).FullName
    $zipPath = Join-Path $Salida "GxBrain-${gx}_$version.zip"
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }

    # Solo lo del contrato en la raíz: GxBrain.dll, GxBrain.package y la carpeta GxBrain.
    $archivos = @(Get-Item -LiteralPath (Join-Path $dir 'GxBrain.dll'), (Join-Path $dir 'GxBrain.package'))
    $archivos += @(Get-ChildItem -LiteralPath (Join-Path $dir 'GxBrain') -Recurse -File |
        Where-Object { $_.Extension -ne '.pdb' -and $_.Extension -ne '.log' })

    # Entrada por entrada para usar «/»: Compress-Archive de Windows PowerShell escribe «\».
    $zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($a in $archivos) {
            $nombre = $a.FullName.Substring($dir.Length).TrimStart('\', '/').Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $a.FullName, $nombre) | Out-Null
        }
    } finally {
        $zip.Dispose()
    }

    # .NET en vez de Get-FileHash: no depende de que se carguen los módulos de PowerShell.
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $flujo = [System.IO.File]::OpenRead($zipPath)
    try { $hash = [System.BitConverter]::ToString($sha.ComputeHash($flujo)).Replace('-', '').ToLowerInvariant() }
    finally { $flujo.Dispose(); $sha.Dispose() }
    $hashes += "$hash  $(Split-Path -Leaf $zipPath)"
    $zips += $zipPath
}
$hashPath = Join-Path $Salida 'SHA256SUMS.txt'
[System.IO.File]::WriteAllText($hashPath, ($hashes -join "`n") + "`n", $utf8)

# --- 4. Notas ---
$notasPath = Join-Path $Salida 'notas.md'
[System.IO.File]::WriteAllText($notasPath, "$seccion`n`n$enlaceCambios`n", $utf8)

# --- 5. README (solo entre los marcadores) ---
if ($ActualizarReadme) {
    $texto = [System.IO.File]::ReadAllText($readme, $utf8)
    $nl = if ($texto.Contains("`r`n")) { "`r`n" } else { "`n" }
    $marcaInicio = '<!-- versiones:inicio -->'
    $marcaFin = '<!-- versiones:fin -->'
    $desde = $texto.IndexOf($marcaInicio)
    $hasta = $texto.IndexOf($marcaFin)
    if ($desde -lt 0 -or $hasta -lt $desde) { throw "README.md no tiene los marcadores de versiones." }

    # Novedades: hasta 5 viñetas de la sección. Anteriores: las 4 secciones siguientes, primera viñeta de cada una.
    $novedades = @($lineas[$inicio..($fin - 1)] | Where-Object { $_ -match '^- ' } | Select-Object -First 5)
    $filas = @()
    $titulo = $null
    for ($i = $fin; $i -lt $lineas.Count -and $filas.Count -lt 4; $i++) {
        if ($lineas[$i] -match '^## (.+?)(\s+- \d{4}-\d{2}-\d{2})?\s*$') { $titulo = $matches[1] }
        elseif ($titulo -and $lineas[$i] -match '^(- |[A-ZÁÉÍÓÚ])(.*)$') {
            $resumen = if ($matches[1] -eq '- ') { $matches[2] } else { $lineas[$i] }
            $filas += "| $titulo | $($resumen.Replace('|', '\|')) |"
            $titulo = $null
        }
    }

    $bloque = @(
        $marcaInicio,
        "[![Última Release](https://img.shields.io/github/v/release/ramunozp/GxBrain)]($repo/releases/latest)",
        '',
        "**Última versión publicada: $version**",
        ''
    ) + $novedades + @('', '| Versión anterior | Lo principal |', '|---|---|') + $filas + @(
        '',
        "[CHANGELOG](CHANGELOG.md) · [Releases]($repo/releases) · $enlaceCambios",
        ''
    )
    $nuevo = $texto.Substring(0, $desde) + ($bloque -join $nl) + $texto.Substring($hasta)
    [System.IO.File]::WriteAllText($readme, $nuevo, $utf8)
    Write-Host "README.md actualizado. Súbelo solo cuando la Release esté publicada." -ForegroundColor Yellow
}

# --- 6. Resumen ---
Write-Host ""
Write-Host "Release $version preparada en: $Salida" -ForegroundColor Green
$hashes | ForEach-Object { Write-Host "  $_" }
Write-Host ""
Write-Host "Pasos manuales para publicar en GitHub:" -ForegroundColor Cyan
Write-Host "  1. Confirma y sube los cambios del repositorio (CHANGELOG.md y, si corresponde, el código)."
Write-Host "  2. En $repo/releases/new crea la etiqueta $etiqueta sobre ese commit."
Write-Host "  3. Título: $etiqueta. Pega como descripción el contenido de $notasPath"
Write-Host "  4. Adjunta los dos archivos:"
$zips | ForEach-Object { Write-Host "       $_" }
Write-Host "  5. Publica (no como borrador ni preliminar) y comprueba que el SHA-256 de cada archivo coincide."
if (-not $ActualizarReadme) {
    Write-Host "  6. Vuelve a ejecutar con -ActualizarReadme y sube el README."
} else {
    Write-Host "  6. Sube el README."
}
