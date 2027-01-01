# Run-Tests.ps1 — Wrapper para dotnet test sobre unidad de red (Y:\)
# Requisito: GeneXus 18 instalado (para ToolRegistry y KbToolBase tests); con -Gx 16, GeneXus 16.
# Uso: .\Run-Tests.ps1              → todos los tests (build GX18)
#       .\Run-Tests.ps1 -Gx 16       → todos los tests contra el build GX16 (constante GX16, DLL de GeneXus 16)
#       .\Run-Tests.ps1 -Filter ...  → filtro NUnit (ej: -Filter "FullyQualifiedName~KbObjectPart")

param(
    [string]$Filter = "",
    [string]$Config = "Debug",
    [ValidateSet('18', '16')]
    [string]$Gx = '18',
    [string]$LocalOut = ""
)

$scriptDir = $PSScriptRoot
$proj = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Tools.Test\GxBrain.Nexus.Tools.Test.csproj"
$cortexProj = Join-Path $scriptDir "src\cortex\GxBrain.Cortex.Test\GxBrain.Cortex.Test.csproj"
$adapterPath = Join-Path $env:USERPROFILE ".nuget\packages\nunit3testadapter\4.6.0\build\net462"

# Salida de los tests en la carpeta temporal del proyecto (V3.1\tmp), separada por versión de GeneXus.
if (-not $LocalOut) {
    $suffix = if ($Gx -eq '16') { "-gx16" } else { "" }
    $LocalOut = Join-Path (Split-Path -Parent $scriptDir) "tmp\GxBrainTests$suffix"
}

# GX16: mismas propiedades que Build-GxBrain.ps1 -Gx 16 (bin\gx16 y obj\gx16, para no mezclar con GX18).
$gxArgs = @()
if ($Gx -eq '16') {
    $gxArgs = @("-p:GxTarget=16", "-p:BaseOutputPath=bin\gx16\", "-p:IntermediateOutputPath=obj\gx16\$Config\")
}

$args = @(
    "test", $proj,
    "-c", $Config,
    "--output", $LocalOut,
    "--test-adapter-path", $adapterPath,
    "--logger", "console;verbosity=normal"
) + $gxArgs
if ($Filter) { $args += @("--filter", $Filter) }

& dotnet @args

# Suite de cortex (pipeline de contexto/conocimiento): runner NUnitLite (Exe), se corre con dotnet run.
# Antes NO se ejecutaba desde este script — por eso los tests del contexto pasaban inadvertidos.
if (-not $Filter) {
    Write-Host "`n=== Suite cortex (contexto/conocimiento) — GeneXus $Gx ===" -ForegroundColor Cyan
    & dotnet run --project $cortexProj -c $Config @gxArgs
}
