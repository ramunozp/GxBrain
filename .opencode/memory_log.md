# ARES Memory Log

| Fecha | Cmd | Solución | Lección |
|-------|-----|----------|---------|
| 2026-08-03 | Bug | `PlanPreValidator.cs` — agregado método `StripComments()` que elimina comentarios GeneXus (`/* */` y `//`) antes de validar referencias de funciones. El regex `FunctionRx = (\w+)\s*\(` se aplicaba sobre todo el código incluyendo comentarios, causando falsos positivos con palabras en español que contienen paréntesis. | Siempre limpiar comentarios del código fuente antes de aplicar regex de validación de referencias. Los comentarios en español pueden contener palabras como "final(archivo)" o "válido(args)" que el regex interpreta como llamadas a funciones inexistentes en la KB. |
| 2026-08-03 | Bug | Compilación: usar `.\Build-GxBrain.ps1` (en `Plugins/`), no `dotnet build` directo. El script incrementa build number en GxBrain.props, compila GxBrain.Nexus.Plugin.csproj y copia DLLs + knowledge a DEPLOY. | En GxBrain V3.1 NUNCA usar `dotnet build` directo. Siempre compilar con `.\Build-GxBrain.ps1` desde `Plugins/`. Para tests usar `.\Run-Tests.ps1`. |
