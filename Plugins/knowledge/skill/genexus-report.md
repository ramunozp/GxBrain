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
1. `check_object_exists` (name, type: Report) — abortar si ya existe
2. `create_object` (name, type: Report, folder)
3. `get_variables_part` — verificar variables actuales
4. `add_variable` — agregar variables necesarias
5. `set_part_content` (SourcePart) — escribir PrintBlock con al menos una banda Detail
6. `set_part_content` (RulesPart) — agregar regla Output si corresponde

### Caso: Modificar Report existente
1. `check_object_exists` (name, type: Report) — confirmar existencia
2. `get_source_part` — leer código actual
3. `get_variables_part` — variables actuales
4. `set_part_content` (SourcePart) — reescribir con cambios

## Validación obligatoria
`knowledge/standards/report_standard.md`

### Checklist antes de confirmar
- [ ] Al menos un PrintBlock con banda Detail (R1 — ERROR si falta)
- [ ] Atributos referenciados en bandas existen en la KB (R3 — ERROR si no)
- [ ] Bindings a DataSelectors/Queries existentes (R4 — ERROR si no)
- [ ] Orden de bandas: Title → Header → Detail → Footer → Summary (R2 — WARNING)

## Restricciones críticas
- Report NO tiene EventsPart ni WebFormPart — no intentar escribirlos
- Parts válidas: SourcePart, RulesPart, VariablesPart
- La banda Detail es obligatoria — sin ella el Report no tiene estructura funcional
- Los atributos referenciados en bandas deben existir en la KB antes de guardar
