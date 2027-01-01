# Templates de Acciones — GxBrain3

## Uso

Estos archivos JSON son ejemplos de un formato de acciones anterior. El codigo actual no los lee. Los `type` (`CREATE_OBJECT`, `ADD_VARIABLE`, etc.) no son nombres de tools: las tools reales son `create_object`, `add_variable`, `add_sdt_variable`, `add_transaction_attribute`, etc. y se usan en un plan con `validate_plan` y `apply_plan`.

## Formato

Cada template contiene un bloque JSON con `"actions"` array.

## Placeholders

Los valores con `{{...}}` deben ser reemplazados por el LLM con datos reales de la KB:

| Placeholder | Descripcion |
|-------------|-------------|
| `{{ObjectName}}` | Nombre del objeto a crear/modificar |
| `{{Description}}` | Descripcion del objeto |
| `{{AttributeName}}` | Nombre del atributo |
| `{{VariableName}}` | Nombre de la variable (sin &) |
| `{{VariableType}}` | Tipo GeneXus (Character, Numeric, etc.) |
| `{{Transaction}}` | Nombre de la Transaction relacionada |

## Templates disponibles

| Archivo | Descripcion |
|---------|-------------|
| `webpanel-login.json` | Ejemplo de creacion de WebPanel con login |
| `transaction-crud.json` | Ejemplo de Transaction CRUD basica |
| `transaction-with-total.json` | Ejemplo de Transaction con Total y Fecha |
| `procedure-report.json` | Ejemplo de Procedure de reporte |
| `domain-si-no.json` | Ejemplo de Domain Si/No |

## Notas

- Los templates son REFERENCIA, no ejecutables. El LLM debe adaptarlos a la KB real.
- Las acciones `ADD_ATTRIBUTE` requieren que el atributo exista en la KB o se cree via `CREATE_OBJECT`.
- Las acciones `ADD_VARIABLE` con tipos complejos (SDT, BC, Domain) requieren que esos objetos existan previamente.
