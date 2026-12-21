<!-- creado por RAMP — actualizado 2026-12-21 -->
# Skills de GxBrain

Cada archivo `genexus-*.md` / `gxbrain-*.md` es un **skill de acción**: triggers, secuencia de tools MCP, parámetros y validaciones. La sintaxis y las reglas del lenguaje viven en `..\rag\*-rag.md` (cada skill indica su RAG de referencia). El índice completo está en `MANIFEST.md`.

## Entorno

- GeneXus 18 build **18.0.14.56748** (U14, GeneXus 18.14).
- El SDK Artech se inicializa solo al cargar el plugin; **no existe** `ArtechContext.Initialize()` en esta build.
- Los skills operan siempre sobre la KB abierta a través de las tools del servidor MCP de GxBrain, no con código C# suelto.

## Cómo usarlos

1. Identifica el tipo de objeto o concepto y abre su skill (p. ej. `genexus-procedure.md`).
2. Lee el RAG referenciado antes de escribir código GeneXus.
3. Sigue la secuencia de tools del skill (verificar existencia → leer parte → modificar → validar).

## Skills transversales

- `genexus-sintaxis.md`, `genexus-parm.md`, `genexus-events.md`, `genexus-variable.md`: sintaxis y reglas generales.
- `genexus-triggers.md`: orden de ejecución de Rules, Triggers y base de datos.
- `genexus-best-practices.md`: auditoría de buenas prácticas.
- `genexus-gxtools.md`: guía de uso de las tools MCP.
