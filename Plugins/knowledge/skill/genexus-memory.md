<!-- skill -->
# Memoria y Variables GeneXus — Skill de Consulta

## Triggers
Activar cuando el usuario pide:
- "optimiza el uso de memoria en [objeto]"
- "cómo manejar colecciones grandes en [Procedure]"
- "este ForEach es eficiente?"
- "variables de qué tipo usar para [caso]"
- "hay problemas de performance por memoria en [objeto]?"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-variable-rag.md`

## Secuencia de herramientas

### Caso: Auditar uso de colecciones en un objeto
1. `check_object_exists` (objectName, objectType) → confirmar existencia
2. `get_source_part` / `get_events_part` → leer código actual
3. Identificar: colecciones sin filtro, ForEach anidados, variables Blob en colecciones
4. Reportar hallazgos con recomendaciones concretas

### Caso: Aplicar corrección de performance
1. Leer código con la part correspondiente
2. Redactar versión corregida
3. Confirmar con el usuario antes de aplicar
4. `set_part_content` → aplicar corrección
5. Confirmar al usuario qué se optimizó

## Principios de optimización

| Principio | Aplicación |
|-----------|------------|
| ForEach con Where | Preferir filtros en el For each vs cargar colección completa |
| Paginación | Si la colección crece mucho, paginar con un DataProvider. No hay un umbral fijo: depende del caso |
| Índices | Verificar que atributos en Where tengan índice definido |
| Close() en recursos | Variables de tipo File: llamar Close() al terminar (lo documenta la referencia oficial de File) |
| Blob en colecciones | Evitar Blob en colecciones grandes: son binarios y ocupan memoria |

## Tabla de tipos de variable

| Tipo | Cuándo usar |
|------|-------------|
| VarChar(n) | Texto con longitud conocida |
| Numeric(p,d) | Importes, contadores, IDs |
| Date | Fechas sin hora |
| DateTime | Timestamps |
| Boolean | Flags |
| Blob | Solo para archivos o datos binarios; en colecciones grandes ocupa mucha memoria |

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | `set_part_content` reemplaza TODO — leer antes de escribir |
| R2 | No cambiar tipos de variables existentes sin verificar impacto |
| R3 | Preferir `add_variable` para agregar variables sin tocar las existentes |
| R4 | Reportar hallazgos antes de modificar — confirmar con el usuario |
