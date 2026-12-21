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
2. `create_object` (objectName, objectType: "Domain", description) → si hay carpeta destino: `move_object_to_folder` (targetFolder)
3. `update_object_property` (objectName, propertyName: DataType, propertyValue: tipo base — ej. `VarChar(100)`, `Numeric(12.2)`, `Date`)
4. Si tiene valores enumerados: `update_object_property` (objectName, propertyName: EnumValues, propertyValue: `"V1:Desc1, V2:Desc2"`)
5. Si tiene validación: `update_object_property` (objectName, propertyName: RegularExpression, propertyValue: patrón POSIX)
6. Si tiene default: `update_object_property` (objectName, propertyName: Default, propertyValue)

### Caso: Modificar dominio existente
1. `check_object_exists` (objectName, objectType: "Domain") → confirmar existencia
2. `get_object_properties` → leer estado actual del dominio
3. `update_object_property` con la propiedad a cambiar

### Caso: Consultar valores de dominio enumerado
1. `get_domain_values` (objectName: nombre del dominio) → retorna lista de valores Id:Descripción

## Restricciones críticas
- Formato obligatorio para EnumValues: `"Id:Descripcion, Id:Descripcion"` — sin este formato falla la validación (R1)
- DataType es obligatorio — sin él el dominio no es válido (R1/R2)
- No usar `Autonumber` en Domain — solo válido en Attribute de Transaction
- No crear dominio autoreferenciado
- Si el nombre sugiere "Precio", "Monto" o "Total" → forzar `Numeric(12.2)` (C3)
- Si el nombre sugiere "Fecha" → forzar `Date` (C3)
- Si el nombre sugiere "Email" → forzar `VarChar(100)` (C3)
- Verificar que no exista dominio duplicado con el mismo propósito semántico antes de crear
