<!-- skill -->
# Variables — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "agrega la variable &X a..."
- "declara una variable de tipo SDT en..."
- "necesito &Messages y &Message en este objeto"
- "agrega variable para manejar errores GAM"
- "el código usa &X pero no está declarada"
- "convierte esta variable a colección"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-variable-rag.md`

## Secuencia de herramientas

### Caso: Agregar variable primitiva (VarChar, Numeric, Date, Boolean, GUID)
1. `check_object_exists` (objectName, objectType) → verificar existencia
2. `get_variables_part` → verificar si la variable ya existe (evitar duplicado)
3. `add_variable` (objectName, objectType, variableName, variableType, length, decimals)

### Caso: Agregar variable SDT (Messages, GAM, SDT custom)
1. `check_object_exists` (objectName, objectType)
2. `get_variables_part` → verificar si ya existe
3. `add_sdt_variable` (objectName, objectType, variableName, sdtName, sdtModule, isCollection)
   - Para `&Message`: sdtName="Messages.Message", sdtModule="GeneXus.Common", isCollection=false
   - Para `&Messages`: sdtName="Messages", sdtModule="GeneXus.Common", isCollection=true

### Caso: Verificar variables antes de escribir código
1. `get_variables_part` → leer variables actuales
2. Para cada variable usada en el código: verificar que esté declarada
3. Si falta alguna: agregar con `add_variable` o `add_sdt_variable` según tipo
4. Luego proceder con `set_part_content` o `add_event`

## Validación obligatoria
Aplicar `knowledge/standards/variable_standard.md` — Fase Red antes de escribir, Fase Green si GeneXus rechaza.

## Restricciones críticas
- Para `&Message` y `&Messages` → usar SIEMPRE `add_sdt_variable`, NUNCA `add_variable`
- `&Message` requiere `&Messages` declarada en el mismo objeto para poder usar `.Add()`
- Propiedad `BasedOn` NO disponible en SDK 18.15.13 (U14) — usar el tipo base del dominio
- Nombres en PascalCase sin prefijo `&` (el `&` lo agrega GeneXus automáticamente)
- `&Message = new()` es OBLIGATORIO antes de cada `&Messages.Add()`
