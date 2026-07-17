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
2. Verificar que el SDT de output existe: `check_object_exists` (sdtName, objectType: "SDT")
3. Si el SDT no existe → crear SDT primero (ver skill genexus-sdt.md)
4. `create_object` (name, type: "DataProvider", [folder])
5. `get_object_properties` → verificar propiedad Output
6. `update_object_property` (propertyName: "Output", value: "[SDTName]") → asignar Output
7. `get_variables_part` → verificar variables existentes
8. Para variables de parámetros: `add_variable` o `add_sdt_variable`
9. Construir source con la sintaxis declarativa del DP
10. `set_part_content` (partName: "SourcePart", content: source del DataProvider)

### Caso: Modificar DataProvider existente

1. `check_object_exists` → confirmar existencia
2. `get_source_part` → leer source actual
3. `get_object_properties` → verificar Output asignado
4. `get_variables_part` → verificar variables
5. Construir source actualizado
6. `set_part_content` (partName: "SourcePart", content: source actualizado)

### Caso: Agregar variables de parámetros

1. `check_object_exists` → confirmar existencia
2. `get_variables_part` → verificar existentes
3. `add_variable` para primitivas (in/out como parm en Rules)
4. `add_sdt_variable` para SDT

## Validación obligatoria
Aplicar `knowledge/standards/dataprovider_standard.md`:
- **Fase Red** antes de escribir código (reglas R1-R5)
- **Fase Green** si GeneXus rechaza el Save() (correcciones C1-C3)

## Restricciones críticas (del standard)

| Regla | Descripción |
|-------|-------------|
| R1 | Propiedad Output DEBE estar definida hacia un SDT o BC — sin Output el DP no sirve |
| R3 | Group sin función de agregación (Sum/Count/Avg/Max/Min) → ERROR de compilación |
| R4 | Nombre del DP debe comenzar con verbo: `Load`, `Get`, `List` |
| R5 | Preferir atributos de la tabla base en Where — navegaciones profundas degradan performance |

### Parts válidos para DataProvider
- `get_source_part` / `set_part_content` (SourcePart) — SI disponible
- `get_variables_part` / `add_variable` / `add_sdt_variable` — SI disponible
- `get_rules_part` / `add_rule` — SI disponible
- EventsPart — NO disponible en DataProvider

### Sintaxis declarativa obligatoria
```genexus
DataProvider ListarClientes
{
    // Output: ClienteDto (colección)
    Cliente
    {
        ClienteId
        ClienteNombre
        ClienteEmail
    }
}
```

### Group requiere función de agregación — SIEMPRE
```genexus
// CORRECTO
Product group ProductCategory
{
    Category = ProductCategory
    TotalSales = Sum(DetailPrice)
    Count = Count(ProductId)
}

// INCORRECTO — error de compilación
Product group ProductCategory
{
    Category = ProductCategory
    // Sin función de agregación → ERROR
}
```
