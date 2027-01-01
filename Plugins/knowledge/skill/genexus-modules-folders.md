<!-- skill -->
# Modules & Folders — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un módulo..."
- "crea una carpeta..."
- "organiza los objetos en..."
- "mueve [objeto] al módulo/carpeta..."
- "agrupa los objetos de..."
- "pon esto bajo..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-modules-folders-rag.md`

## Secuencia de herramientas

### Caso: Crear módulo nuevo
1. `search_kb_objects` (nameFilter: nombreMódulo, objectType: "Module") → verificar que no existe ya
2. `create_object` (objectName, objectType: "Module", description; si tiene módulo padre: `module`)
3. Si tiene subcarpetas: ejecutar caso Crear carpeta bajo el módulo recién creado

### Caso: Crear carpeta dentro de un módulo
1. `check_object_exists` (objectName: nombre del módulo padre, objectType: "Module") → el módulo padre debe existir
2. `create_object` (objectName, objectType: "Folder", description, module: nombre del módulo padre)

### Caso: Mover objeto a módulo o carpeta
1. `check_object_exists` (objectName: objeto a mover)
2. `check_object_exists` (objectName: destino, objectType: "Module" o "Folder") → si no existe el destino, crear primero
3. `move_object_to_folder` (objectName, targetFolder: nombre del módulo/carpeta destino)

## Restricciones críticas
- Módulo padre debe existir antes de crear el módulo hijo (R2)
- Un Módulo siempre tiene otro Módulo como padre — nunca una Carpeta como padre
- Una Carpeta nunca puede contener Módulos — solo objetos y subcarpetas
- Profundidad máxima de carpetas: no verificada en la referencia; no la trates como regla (R4)
- Nombres descriptivos — no usar `Carpeta1`, `Modulo2`
- Si el módulo no existe al asignar un objeto, crearlo antes, en el mismo plan (C1). Los objetos nuevos se crean directamente dentro con el parámetro `module` de `create_object`; `move_object_to_folder` es solo para objetos que ya existían
- Jerarquía válida: `Root Module → Módulo → Módulo → Carpeta → Carpeta`
- Jerarquía inválida: `Root Module → Módulo → Carpeta → Módulo`
