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

### Caso: Agregación dentro de un elemento de DataProvider
1. `check_object_exists` (objectName, objectType: "DataProvider")
2. `get_source_part` (objectName, objectType: "DataProvider") → leer código actual del DataProvider
3. Asignar la fórmula al elemento del grupo, por ejemplo `TotalVentas = Sum(OrderAmount, OrderStatus = OrderStatusType.Complete, 0)`
4. `set_part_content` (objectName, objectType: "DataProvider", partName: "SourcePart", content)

El DataProvider no tiene cláusula `group`: la agregación va en la fórmula, no en un bloque `group`.

## Restricciones críticas
- Fórmulas válidas: `Average`, `Count`, `Sum` (agregación) y `Find`, `Max`, `Min` (búsqueda). `Avg` no existe.
- Sintaxis: `Función(<atributo>, <condición>, <valor por defecto>)`; `Max` y `Min` aceptan un cuarto argumento con el atributo de salida.
- `Exists` nunca se usa en una expresión ni en una cláusula.
- Para contar existencia: `Count(<atributo>, <condición>, 0) > 0`.

Fuente: referencia de fórmulas de GeneXus 18.
