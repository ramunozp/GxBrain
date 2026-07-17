<!-- skill -->
# Document — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un Document para generar..."
- "genera un PDF/DOCX de [entidad]"
- "necesito un documento de contrato/reporte..."
- "verifica si el Document [nombre] existe"
- "lista los Documents de la KB"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-document-rag.md`

## Secuencia de herramientas

### Caso: Crear Document nuevo
1. `check_object_exists` (objectName, objectType: "Document") → verificar que no exista
2. `create_object` (name, type: "Document", description)
3. `get_object_context` (objectName) → confirmar creación y ver propiedades disponibles

> **Nota:** La plantilla (template.docx/.html) y el formato de salida (PDF/DOCX/HTML) se configuran en el IDE de GeneXus, no vía MCP.

### Caso: Verificar Document existente
1. `check_object_exists` (objectName, objectType: "Document")
2. `get_object_context` (objectName) → leer propiedades y descripción

### Caso: Listar Documents en la KB
1. `list_objects_by_type` (objectType: "Document")

### Caso: Leer propiedades de un Document
1. `check_object_exists` → confirmar existencia
2. `get_object_properties` (objectName) → leer Template, OutputFormat, y otras propiedades configuradas

## Validación obligatoria
Aplicar `knowledge/standards/document_standard.md`

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | Plantilla y formato de salida se configuran en el IDE — no editables vía MCP |
| R2 | Nombre de salida debe estar definido antes de usar en producción |
| R3 | Verificar existencia con `check_object_exists` antes de cualquier operación |
| R4 | Documentar la fuente de datos y formato esperado en la descripción del objeto |
