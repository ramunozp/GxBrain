# Templates de Acciones — GxBrain3

## Uso

Estos archivos JSON son ejemplos de como estructurar las acciones que el LLM debe generar en su respuesta. Son inyectados en el system prompt via `PromptBuilder.cs` para que el LLM tenga referencia visual del formato exacto.

## Formato

Cada template contiene un bloque JSON con `"actions"` array. Las acciones deben seguir el vocabulario canonico definido en `structure/actions.md`.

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
