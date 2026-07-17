param([string]$Filter = "")
# Workaround: Y: es unidad de red y testhost.net48 no honra loadFromRemoteSources,
# por lo que NUnit3.TestAdapter no carga desde Y:. Copiamos el output a una carpeta
# local temporal y corremos dotnet vstest ahi.
$ErrorActionPreference = "Stop"
$proj = "Y:\GxBrain\V3.1\Plugins\src\nexus\GxBrain.Nexus.Tools.Test\GxBrain.Nexus.Tools.Test.csproj"
dotnet build $proj -c Debug --nologo -v q | Out-Null
$src = "Y:\GxBrain\V3.1\Plugins\src\nexus\GxBrain.Nexus.Tools.Test\bin\Debug\net48"
$dst = "$env:TEMP\gxbtest"
if (Test-Path $dst) { Remove-Item $dst -Recurse -Force }
New-Item -ItemType Directory -Path $dst | Out-Null
Copy-Item "$src\*" $dst -Recurse -Force
$dll = "$dst\GxBrain.Nexus.Tools.Test.dll"
if ([string]::IsNullOrWhiteSpace($Filter)) {
    & dotnet vstest $dll
} else {
    & dotnet vstest $dll --TestCaseFilter:"FullyQualifiedName~$Filter"
}
