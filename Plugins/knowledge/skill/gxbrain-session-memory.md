<!-- skill -->
# Session Memory — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "repite la última petición"
- "repite lo anterior" / "haz lo mismo de antes"
- "recuerda cuando hablamos de..."
- "¿qué hicimos con [objeto]?"
- "busca en la sesión cuando..."
- "antes le pedí que..."
- "encuentra cuando mencioné..."
- "¿qué exporté antes?"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/gxbrain-session-memory-rag.md`

## Secuencia de herramientas

### Caso: Usuario pide repetir la última acción
1. `get_recent_history` (count: 1) → obtener la interacción más reciente
2. Extraer el campo `prompt` de la entrada recuperada
3. Ejecutar ese prompt como si el usuario lo hubiera escrito ahora — NO solo mostrar el texto

### Caso: Usuario referencia algo específico del pasado
1. `search_history` (query: término relevante) → buscar en historial FTS
2. Si se encuentran resultados: mostrar o re-ejecutar la operación según intención del usuario
3. Si no hay resultados: informar al usuario que no se encontró esa referencia en la sesión

### Caso: Usuario pide resumen de acciones recientes
1. `get_recent_history` (count: 5) → obtener últimas 5 interacciones
2. Presentar resumen al usuario (no re-ejecutar — solo informar)

## Cuándo NO usar estas tools
- Si el historial ya está visible en el contexto actual de la conversación: usar lo que ya se tiene
- Si el usuario hace una pregunta nueva sin referencia al pasado

## Validación obligatoria
Aplicar `knowledge/standards/memory_standard.md`

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | Nunca inventar historial — solo datos que retornen las tools |
| R2 | Al "repetir" una acción: ejecutarla, no solo mostrar el texto recuperado |
| R3 | `get_recent_history` máximo count=20; `search_history` retorna max_results configurables |
| R4 | Si la tool retorna vacío: informar al usuario, no inventar registros |
