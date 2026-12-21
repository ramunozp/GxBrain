<!-- skill -->
# Report — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- Crear un reporte / informe impreso / PDF
- Agregar un Report a la KB
- Modificar el source de un Report existente
- Agregar bandas, PrintBlock, columnas a un Report
- Configurar salida impresa de datos

## RAG de referencia
`knowledge/rag/genexus-report-rag.md`

## Secuencia de herramientas

### Caso: Crear Report nuevo
1. `check_object_exists` (objectName, objectType: Report) — abortar si ya existe
2. `create_object` (objectName, objectType: Report, description); si debe ir en una carpeta/módulo: `move_object_to_folder` (objectName, objectType: Report, targetFolder)
3. `get_variables_part` — verificar variables actuales
4. `add_variable` (objectName, variableName, dataType, length, description, columnTitle) — agregar variables necesarias
5. `set_part_content` (objectName, objectType: Report, partName: "SourcePart", content) — escribir PrintBlock con al menos una banda Detail
6. `set_part_content` (objectName, objectType: Report, partName: "RulesPart", content) — agregar regla Output si corresponde

### Caso: Modificar Report existente
1. `check_object_exists` (objectName, objectType: Report) — confirmar existencia
2. `get_source_part` — leer código actual
3. `get_variables_part` — variables actuales
4. `set_part_content` (objectName, objectType: Report, partName: "SourcePart", content) — reescribir con cambios

## Restricciones críticas
- Report NO tiene EventsPart ni WebFormPart — no intentar escribirlos
- Parts válidas: SourcePart, RulesPart, VariablesPart
- La banda Detail es obligatoria — sin ella el Report no tiene estructura funcional
- Los atributos referenciados en bandas deben existir en la KB antes de guardar
