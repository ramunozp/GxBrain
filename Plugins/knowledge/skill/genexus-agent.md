<!-- skill -->
# Agent — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un Agent GeneXus..."
- "necesito un agente que..."
- "configura un Agent con tools..."
- "¿cómo se crea un Agent en GeneXus?"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-agent-rag.md`

## ⚠️ Restricción crítica de versión

**El objeto Agent NO está disponible en GeneXus 18. Requiere GeneXus 19+.**

Esta KB corre sobre GeneXus 18 Build 18.15.13 (U14). Si el usuario pide crear un Agent, informar esta limitación y no intentar la creación.

## Secuencia de herramientas (solo para verificación/consulta)

### Caso: Verificar si Agent existe en la KB
1. `check_object_exists` (objectName, objectType: "Agent") → confirmar existencia
   - Si falla: puede ser porque no existe O porque el tipo no está soportado en GX18

### Caso: Listar Agents en la KB (si KB es GX19+)
1. `list_objects_by_type` (objectType: "Agent")

### Caso: Leer configuración de un Agent existente (KB GX19+)
1. `check_object_exists` (objectName, objectType: "Agent")
2. `get_object_context` (objectName) → leer prompt, tools configurados

## Validación obligatoria
Aplicar `knowledge/standards/agent_standard.md`

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | ❌ No disponible en GeneXus 18 — informar al usuario y no intentar crear |
| R2 | Solo disponible en GeneXus 19+ |
| R3 | Si el usuario insiste, verificar versión de KB con `get_kb_info` antes de proceder |
| R4 | Prompt del Agent debe describir comportamiento, herramientas y límites del agente |
