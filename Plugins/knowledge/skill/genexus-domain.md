<!-- skill -->
# Domain — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un dominio..."
- "define el tipo para..."
- "quiero un dominio enumerado..."
- "agrega valores al dominio..."
- "modifica el tipo base del dominio..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-domain-rag.md`

## Secuencia de herramientas

### Caso: Crear dominio nuevo
1. `check_object_exists` (objectName, objectType: "Domain") → si existe, pasar al caso Modificar
2. `create_object` con tipo y valores en la MISMA llamada: objectName, objectType: "Domain", description, `module` o `folder` si aplica, `dataType` (obligatorio en la práctica: sin él queda Numeric(4)), `length`/`decimals`/`signed` si no van dentro de `dataType`, y `enumValues` si es enumerado
3. No hace falta `update_object_property` ni configurar `ControlType`/`ControlValues`: GeneXus muestra el dominio enumerado como combo
4. `get_domain_values` para confirmar lo guardado

Ejemplo de dominio enumerado:
```json
{"tool":"create_object","parameters":{
  "objectName":"EstadoSolicitud","objectType":"Domain","description":"Estado de una solicitud",
  "dataType":"VarChar(3)",
  "enumValues":[
    {"name":"Pendiente","value":"PEN","description":"Pendiente"},
    {"name":"EnRevision","value":"REV","description":"En revisión"},
    {"name":"Aprobada","value":"APR","description":"Aprobada"}
  ]}}
```

- `dataType`: `Numeric`, `Character`, `VarChar`, `LongVarChar`, `Date`, `DateTime`, `Boolean`, `GUID`, con largo y decimales opcionales (`VarChar(40)`, `Numeric(12.2)`)
- `name`: letras, números y `_`, empieza con letra, sin acentos ni espacios; `name` y `description` no se repiten
- `value`: sin comillas, debe caber en el largo; numérico si el dominio es Numeric

### Caso: Modificar dominio existente
1. `check_object_exists` (objectName, objectType: "Domain") → confirmar existencia
2. `get_object_properties` → leer estado actual del dominio
3. `update_object_property` con la propiedad a cambiar: `DataType` (`VarChar(10)`), `Length`, `Decimals`, `Signed` o `EnumValues` (la lista JSON completa como texto; reemplaza los valores anteriores). Si devuelve error, el cambio no se aplicó: no lo des por hecho

### Caso: Consultar valores de dominio enumerado
1. `get_domain_values` (objectName: nombre del dominio) → retorna tipo, largo, decimales y la lista de valores (name, value, description)

## Restricciones críticas
- Valores enumerados: lista `{name, value, description}` (se acepta también el texto `"Valor:Descripcion, Valor:Descripcion"`)
- DataType es obligatorio — sin él el dominio no es válido (R1/R2)
- No usar `Autonumber` en Domain — solo válido en Attribute de Transaction
- No crear dominio autoreferenciado
- El tipo lo decide el usuario o la KB existente: las tools no infieren el tipo por el nombre. Si no lo indicó, pregunta antes de crear
- Las tools de dominio manejan `DataType`, `Length`, `Decimals`, `Signed` y `EnumValues`. El `Default` del dominio no se configura con ellas
- Verificar que no exista dominio duplicado con el mismo propósito semántico antes de crear
