<!-- skill -->
# Language — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un idioma [nombre] en la KB"
- "agrega soporte para [idioma] en la aplicación"
- "verifica si el idioma [código] existe"
- "lista los idiomas disponibles en la KB"
- "configura el idioma [nombre] con código ISO [código]"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-language-rag.md`

## Secuencia de herramientas

### Caso: Crear Language nuevo
1. `check_object_exists` (objectName, objectType: "Language") → verificar que no exista
2. `create_object` (name, type: "Language", description)
3. `get_object_context` → confirmar creación

> **Nota:** Las traducciones de los mensajes y el código ISO del idioma se configuran en el IDE de GeneXus, no vía MCP.

### Caso: Verificar Language existente
1. `check_object_exists` (objectName, objectType: "Language") → confirmar existencia
2. `get_object_context` (objectName) → leer propiedades configuradas

### Caso: Listar Languages en la KB
1. `list_objects_by_type` (objectType: "Language") → listar todos los idiomas configurados

### Caso: Consultar propiedades de un Language
1. `check_object_exists` → confirmar existencia
2. `get_object_properties` (objectName) → leer código ISO, nombre y configuración regional

## Validación obligatoria
Aplicar `knowledge/standards/language_standard.md`

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | Código ISO debe ser un código válido (es-ES, en-US, pt-BR, etc.) |
| R2 | Las traducciones de mensajes se cargan en el IDE — no editables vía MCP |
| R3 | Verificar existencia antes de crear — evitar duplicados |
| R4 | Claves de traducción deben ser únicas dentro de cada Language |
