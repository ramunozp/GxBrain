<!-- skill -->
# Procedure — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un procedure..."
- "agrega/modifica el source de..."
- "implementa lógica en un procedure..."
- "agrega parámetros a..."
- "convierte este código a un procedure..."
- "el procedure necesita hacer CRUD de..."
- "agrega una subrutina a..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-procedure-rag.md`

## Secuencia de herramientas

### Caso: Crear Procedure nuevo

1. `check_object_exists` (objectName, objectType: "Procedure") → verificar que no exista
2. `create_object` (objectName, objectType: "Procedure", description); si debe ir en una carpeta/módulo: `move_object_to_folder` (objectName, objectType: "Procedure", targetFolder)
3. Si tiene parámetros: `get_variables_part` → verificar variables existentes
4. Para variables primitivas: `add_variable` (objectName, variableName, dataType, length, description, columnTitle)
5. Para variables SDT: `add_sdt_variable` (objectName, variableName, sdtName, sdtModule, description)
6. `get_rules_part` → leer reglas actuales
7. Definir el `parm()` multilínea en las reglas con `set_part_content` (objectName, objectType: "Procedure", partName: "RulesPart", content) — ver skill Parm; el SourcePart solo lleva la lógica
8. `set_part_content` (partName: "SourcePart", content: código completo)

### Caso: Modificar Procedure existente

1. `check_object_exists` → confirmar existencia
2. `get_source_part` → leer contenido actual
3. `get_variables_part` → verificar variables declaradas
4. `get_rules_part` → leer reglas/parm actuales
5. Construir nuevo contenido respetando bloques WWP si existen
6. `set_part_content` (partName: "SourcePart", content: código actualizado)

### Caso: Agregar variable a Procedure existente

1. `check_object_exists` → confirmar existencia
2. `get_variables_part` → verificar que la variable no exista ya
3. Para primitiva: `add_variable` (objectName, variableName, dataType, length, description, columnTitle)
4. Para SDT: `add_sdt_variable` (objectName, variableName, sdtName, sdtModule, isCollection, description)

### CRUD: usar BC si la Transaction tiene BusinessComponent = true, For Each si no
- Create con BC: `&var = new(); &var.Attr = &val; &var.Save()`
- Create con For Each: `New ... EndNew`
- Read con For Each: `For Each Where AttrId = &id ... EndFor`
- Parámetros `out:` de tipo SDT requieren `new()` antes del primer uso
