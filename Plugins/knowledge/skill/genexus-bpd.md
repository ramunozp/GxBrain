<!-- skill -->
# BPD (Business Process Diagram) — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un diagrama de proceso para..."
- "modela el flujo de [proceso]"
- "verifica si el BPD [nombre] existe"
- "muestra los BPDs de la KB"
- "cómo está estructurado el proceso [nombre]"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-bpd-rag.md`

## Secuencia de herramientas

### Caso: Verificar si un BPD existe
1. `check_object_exists` (objectName, objectType: "BPD") → confirmar existencia
2. Si existe: `get_object_context` (objectName) → leer estructura del proceso

### Caso: Crear BPD nuevo
1. `check_object_exists` (objectName, objectType: "BPD") → verificar que no exista
2. `create_object` (name, type: "BPD", description)
3. `get_object_context` → confirmar creación

> **Nota:** La estructura interna del BPD (tareas, eventos, compuertas, transiciones) se configura en el IDE visual de GeneXus — no es editable mediante MCP tools de texto.

### Caso: Listar BPDs en la KB
1. `list_objects_by_type` (objectType: "BPD") → listar todos los diagramas de proceso

### Caso: Obtener contexto de un BPD existente
1. `check_object_exists` (objectName, objectType: "BPD")
2. `get_object_context` (objectName) → leer propiedades y descripción

## Validación obligatoria
Aplicar `knowledge/standards/bpd_standard.md`

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | La estructura interna (nodos, transiciones) no es editable vía MCP — requiere IDE visual |
| R2 | Todo flujo BPD debe tener nodo Start y nodo End definidos |
| R3 | Verificar existencia con `check_object_exists` antes de cualquier operación |
| R4 | Evitar nodos huérfanos — todos los nodos deben estar conectados en el flujo |
