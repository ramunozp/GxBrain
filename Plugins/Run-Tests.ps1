# Run-Tests.ps1 — Wrapper para dotnet test sobre unidad de red (Y:\)
# Requisito: GeneXus 18 instalado (para ToolRegistry y KbToolBase tests)
# Uso: .\Run-Tests.ps1              → todos los tests
#       .\Run-Tests.ps1 -Filter ...  → filtro NUnit (ej: -Filter "FullyQualifiedName~KbObjectPart")

param(
    [string]$Filter = "",
    [string]$Config = "Debug",
    [string]$LocalOut = "$env:TEMP\GxBrainTests"
)

$scriptDir = $PSScriptRoot
$proj = Join-Path $scriptDir "src\nexus\GxBrain.Nexus.Tools.Test\GxBrain.Nexus.Tools.Test.csproj"
$cortexProj = Join-Path $scriptDir "src\cortex\GxBrain.Cortex.Test\GxBrain.Cortex.Test.csproj"
$adapterPath = Join-Path $env:USERPROFILE ".nuget\packages\nunit3testadapter\4.6.0\build\net462"

$args = @(
    "test", $proj,
    "-c", $Config,
    "--output", $LocalOut,
    "--test-adapter-path", $adapterPath,
    "--logger", "console;verbosity=normal"
)
if ($Filter) { $args += @("--filter", $Filter) }

& dotnet @args

# Suite de cortex (pipeline de contexto/conocimiento): runner NUnitLite (Exe), se corre con dotnet run.
# Antes NO se ejecutaba desde este script — por eso los tests del contexto pasaban inadvertidos.
if (-not $Filter) {
    Write-Host "`n=== Suite cortex (contexto/conocimiento) ===" -ForegroundColor Cyan
    & dotnet run --project $cortexProj -c $Config
}
