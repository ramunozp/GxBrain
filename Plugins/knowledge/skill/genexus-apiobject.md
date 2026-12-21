<!-- skill -->
# API Object — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un API Object"
- "wrapper para consumir un servicio externo"
- "integra con esta API externa"
- "llama a este endpoint HTTP desde GeneXus"
- "objeto para consumir REST externo"
- "External Object HTTP"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-apiobject-rag.md`

## Secuencia de herramientas

### Caso: Crear API Object que consume un servicio externo
1. `check_object_exists` (objectName, objectType="Procedure") → verificar que no exista el wrapper
2. `create_object` (objectName, objectType="Procedure", description) → si hay carpeta destino: `move_object_to_folder` (targetFolder)
3. `add_variable` (objectName, variableName, dataType, description, columnTitle) → `&RestCode` (Numeric), variables para request/response
4. Si la respuesta es estructurada: `add_sdt_variable` para el SDT de respuesta
5. `set_part_content` (objectName, objectType="Procedure", partName="SourcePart", content) → escribir código con:
   - `[RestPath]` hacia el endpoint externo
   - `[Description]` descriptivo
   - `[SecurityPermission]` si corresponde
   - Lógica HTTP + manejo de `&RestCode` y `&RestError`

### Caso: Agregar método a un API Object existente
1. `check_object_exists` (objectName, objectType="Procedure")
2. `get_source_part` → leer estructura actual del objeto
3. `get_variables_part` → verificar variables disponibles
4. Si se necesitan nuevas variables: `add_variable` o `add_sdt_variable`
5. `set_part_content` (partName="SourcePart") → agregar nuevo método respetando la estructura existente
6. Verificar que el nuevo método declare `&RestCode` en todos sus caminos

### Caso: Verificar y corregir API Object incompleto
1. `check_object_exists` (objectName, objectType)
2. `get_source_part` → revisar métodos definidos
3. `get_variables_part` → verificar que `&RestCode`, `&RestError` estén declarados
4. Identificar métodos sin `[Description]` o sin `&RestCode`
5. `set_part_content` (partName="SourcePart") → completar los métodos faltantes

## Restricciones críticas
- Cada método HTTP del API Object debe tener `&RestCode` asignado en todos los caminos — sin él la respuesta HTTP es incorrecta
- `[Description]` requerido en cada método para documentación OpenAPI automática
- Métodos POST/PUT deben validar entrada antes de ejecutar — no procesar datos sin validar
- Separar la lógica de llamada HTTP de la lógica de negocio — un API Object es solo un conector
- Verificar `&RestError` después de cada llamada externa antes de procesar la respuesta
