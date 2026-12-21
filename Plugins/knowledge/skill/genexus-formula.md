<!-- skill -->
# Fórmulas de Agregación — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "suma/cuenta/promedia los registros de..."
- "calcula el total de ventas por cliente"
- "agrega Sum() / Count() / Average() / Max() / Min() en..."
- "agrupa por categoría y suma montos"
- "el DataProvider necesita agregaciones"
- "calcula estadísticas sobre una colección"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-formula-rag.md`

## Secuencia de herramientas

### Caso: Agregar fórmula de agregación en código de Procedure o DataProvider
1. `check_object_exists` (objectName, objectType) → verificar existencia
2. `get_source_part` (objectName, objectType) → leer código actual
3. Construir expresión de agregación según patrón verificado (ver restricciones)
4. `set_part_content` (objectName, objectType, partName: "SourcePart", content) → escribir código actualizado con la fórmula

### Caso: Agregar variables para capturar resultado de la fórmula
1. `get_variables_part` → verificar si las variables de resultado ya existen
2. `add_variable` (objectName, variableName, dataType, length, decimals, description, columnTitle) por cada variable faltante (tipo Numeric con decimales apropiados)
3. Luego proceder con `set_part_content`

### Caso: DataProvider con Group y agregaciones
1. `check_object_exists` (objectName, objectType: "DataProvider")
2. `get_source_part` (objectName, objectType: "DataProvider") → leer código actual del DataProvider
3. Construir bloque `return Entidad group Entidad.Campo { Campo = Sum(...) }`
4. `set_part_content` (objectName, objectType: "DataProvider", partName: "SourcePart", content)

## Restricciones críticas
- `Sum()` solo sobre campos numéricos — no sobre VARCHAR o Date
- `Group` SIEMPRE con función de agregación (Sum/Count/Avg/Max/Min)
- Máximo 1 nivel de anidación — `Sum(Max(...))` NO está permitido
- Filtro implícito por PK en `For Each`: usar `Unique` para romperlo si se necesita agregación total
- Filtros `Where` en fórmulas: preferir atributos indexados para performance
- `Average()` sobre enteros puede perder precisión — usar Numeric con decimales
