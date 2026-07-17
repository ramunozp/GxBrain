<!-- skill -->
# Folder — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea una carpeta para organizar..."
- "mueve los objetos de X a una carpeta..."
- "organiza los procedimientos en una carpeta..."
- "¿cómo estructuro los objetos de la KB en carpetas?"
- "agrupa estos objetos bajo una carpeta..."
- "crea una subcarpeta dentro de..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-folder-rag.md`

## Secuencia de herramientas

### Caso: Crear Folder nuevo
1. `check_object_exists` (objectName, objectType: "Folder") → verificar que no exista
2. `create_object` (name, type: "Folder", description, [folder: carpeta padre si aplica])
3. `get_object_context` → confirmar creación

### Caso: Mover objetos a un Folder
1. `check_object_exists` (objectName: nombre del folder, objectType: "Folder") → confirmar existencia del destino
2. `check_object_exists` (objectName: objeto a mover) → confirmar que el objeto existe
3. `move_object_to_folder` (objectName, targetFolder: nombre del folder destino)

### Caso: Listar objetos dentro de un Folder
1. `get_object_context` (objectName: nombre del folder) → ver contenido y estructura

### Caso: Crear estructura de folders jerárquica
1. `create_object` (name: "NombreCarpetaPadre", type: "Folder")
2. `create_object` (name: "NombreSubcarpeta", type: "Folder", folder: "NombreCarpetaPadre")
3. `move_object_to_folder` para cada objeto que corresponda

## Validación obligatoria
Aplicar `knowledge/standards/folder_standard.md`:
- Fase Red antes de crear estructura de folders

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | Folder no brinda encapsulamiento — solo organización jerárquica (Module sí encapsula) |
| R2 | Máximo 3 niveles de profundidad recomendados |
| R3 | Folder siempre pertenece a un módulo o al root de la KB |
| R4 | No contiene módulos — solo objetos y subcarpetas |
| R5 | `move_object_to_folder` requiere que el folder destino exista previamente |
