<!-- skill -->
# Attribute — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un atributo..."
- "agrega el campo/columna..."
- "define el atributo para..."
- "agrega [campo] a la transacción..."
- "modifica el tipo del atributo..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-attribute-rag.md`

## Secuencia de herramientas

### Caso: Crear atributo nuevo en la KB
1. `check_object_exists` (objectName, objectType: "Attribute") → si existe, ir al caso Modificar
2. `create_object` (objectName, objectType: "Attribute", description)
3. `update_object_property` (objectName, propertyName: DataType o Domain, propertyValue: tipo base o nombre de dominio existente)
4. Si corresponde: `update_object_property` (objectName, propertyName: Length / Decimals / Description, propertyValue)

### Caso: Agregar atributo existente a una Transaction
1. `check_object_exists` (objectName: nombre de la Transaction, objectType: "Transaction") → verificar que la Transaction existe
2. `check_object_exists` (objectName: nombre del atributo, objectType: "Attribute") → verificar que el atributo existe en la KB
3. `add_transaction_attribute` (objectName: nombre de la Transaction, objectType: "Transaction", attributeName, dataType/length/decimals si aplica, description, columnTitle)

### Caso: Modificar atributo existente
1. `check_object_exists` (objectName, objectType: "Attribute") → confirmar existencia
2. `get_object_properties` → leer estado actual
3. `update_object_property` con la propiedad a cambiar

## Restricciones críticas
- Todo atributo debe tener dominio asignado o tipo explícito — no se permiten sin tipo (R1)
- El dominio referenciado debe existir en la KB antes de asignarlo (R2)
- Si el atributo es Boolean, usar dominio `SiNo` o `VerdaderoFalso` por convención (R5)
- Nombres en PascalCase que reflejen el negocio — ej. `ClienteNombre`, no `nombre` ni `campo1`
- Longitud coherente con el propósito — VARCHAR(40) no sirve para UUIDs de 36 chars (R4)
- No crear atributos duplicados para el mismo concepto en distintas Transactions — reusar el mismo atributo
