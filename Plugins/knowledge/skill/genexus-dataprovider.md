<!-- skill -->
# DataProvider — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un DataProvider para..."
- "implementa una consulta de datos con DataProvider..."
- "necesito listar/obtener datos de..."
- "crea un DP que filtre/agrupe/ordene..."
- "el DataProvider necesita output hacia un SDT..."
- "modifica el source del DataProvider..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-dataprovider-rag.md`

## Secuencia de herramientas

### Caso: Crear DataProvider nuevo

1. `check_object_exists` (objectName, objectType: "DataProvider") → verificar que no exista
2. Verificar que el SDT de output existe: `check_object_exists` (objectName: nombre del SDT, objectType: "SDT")
3. Si el SDT no existe → crear SDT primero (ver skill genexus-sdt.md)
4. `create_object` (objectName, objectType: "DataProvider", description) → si hay carpeta destino: `move_object_to_folder` (targetFolder)
5. `get_object_properties` → verificar propiedad Output
6. `update_object_property` (objectName, propertyName: "Output", propertyValue: "[SDTName]") → asignar Output
7. `get_variables_part` → verificar variables existentes
8. Para variables de parámetros: `add_variable` (objectName, variableName, dataType, description, columnTitle) o `add_sdt_variable` (objectName, variableName, sdtName, description)
9. Construir source con la sintaxis declarativa del DP
10. `set_part_content` (objectName, objectType: "DataProvider", partName: "SourcePart", content: source del DataProvider)

### Caso: Modificar DataProvider existente

1. `check_object_exists` → confirmar existencia
2. `get_source_part` → leer source actual
3. `get_object_properties` → verificar Output asignado
4. `get_variables_part` → verificar variables
5. Construir source actualizado
6. `set_part_content` (objectName, objectType: "DataProvider", partName: "SourcePart", content: source actualizado)

### Caso: Agregar variables de parámetros

1. `check_object_exists` → confirmar existencia
2. `get_variables_part` → verificar existentes
3. `add_variable` (objectName, variableName, dataType, description, columnTitle) para primitivas (in/out como parm en Rules)
4. `add_sdt_variable` (objectName, variableName, sdtName, description) para SDT

### Restricción: Group siempre con función de agregación
```
// INCORRECTO — error de compilación
Product group ProductCategory
{
    Category = ProductCategory
    // Sin función de agregación → ERROR
}
```
