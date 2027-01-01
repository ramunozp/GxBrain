<!-- skill -->
# Serialization — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "serializa este SDT a JSON"
- "convierte la respuesta a JSON"
- "parsea este JSON en un SDT"
- "usa ToJson / FromJson"
- "el Procedure necesita devolver JSON"
- "deserializa el body de la request"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-serialization-rag.md`

## Secuencia de herramientas

### Caso: Agregar ToJson() en SourcePart de un Procedure existente
1. `check_object_exists` (objectName, objectType="Procedure")
2. `get_variables_part` → verificar que existe la variable SDT con tipo correcto
3. Si falta la variable SDT: `add_sdt_variable` (objectName, variableName, sdtName, description)
4. `get_source_part` → leer código actual
5. `set_part_content` (partName: "SourcePart") → insertar `&json = &sdt.ToJson()` en el punto correcto

### Caso: Deserializar JSON de entrada (FromJson)
1. `check_object_exists` (objectName, objectType)
2. `get_variables_part` → verificar variable SDT de destino y variable string de entrada
3. Si faltan: `add_sdt_variable` + `add_variable` para el string JSON
4. `get_source_part` → leer código actual
5. `set_part_content` (partName: "SourcePart") → insertar bloque FromJson + verificación del resultado booleano de `FromJson`

### Caso: Deserializar array JSON a colección
1. `check_object_exists` (objectName, objectType)
2. `get_variables_part` → verificar variable Collection of SDT
3. Si falta: `add_sdt_variable` (objectName, variableName, sdtName, isCollection: true, description)
4. `get_source_part` → leer código actual
5. `set_part_content` (partName: "SourcePart") → insertar `&IsOk = &coleccion.FromJson(&jsonArray)` (la variable colección ya declarada)

## Restricciones críticas
- `FromJson()` devuelve Boolean: verificarlo (`If &IsOk`) — nunca asumir que el JSON es válido
- `ToJson()` solo aplica a variables SDT — no a atributos primitivos ni variables sueltas
- No serializar datos sensibles (passwords, tokens): verificar qué campos incluye el SDT
- `ToJson(0)` excluye los datos adicionales (`initialized`, `gx_mode`, `<campo>_z`, `<campo>_GXI`); con `ToJson()` (por defecto) se incluyen
