# Acciones GeneXus — Vocabulario Canónico

Todas las acciones que el LLM puede generar para modificar la KB. Los parámetros aquí definidos son los únicos válidos.

---

## UPDATE_SOURCE
Reemplaza el código fuente de una Part específica del objeto.

| Parámetro | Tipo | Requerido | Descripción |
|-----------|------|-----------|-------------|
| objectName | string | Sí | Nombre del objeto |
| source | string | Sí | Código fuente nuevo completo |
| part | string | No | Nombre de la Part (EventsPart, SourcePart, RulesPart, etc). Default: SourcePart |

---

## ADD_EVENT
Agrega un evento a un objeto (WebPanel, Panel, Transaction, Procedure).

| Parámetro | Tipo | Requerido | Descripción |
|-----------|------|-----------|-------------|
| objectName | string | Sí | Nombre del objeto |
| eventName | string | Sí | Nombre del evento (Start, Refresh, Load, Enter) |
| code | string | Sí | Código del evento (líneas entre Event y EndEvent, sin incluir Event/EndEvent) |

---

## ADD_VARIABLE
Agrega una variable a un objeto.

| Parámetro | Tipo | Requerido | Descripción |
|-----------|------|-----------|-------------|
| objectName | string | Sí | Nombre del objeto |
| variableName | string | Sí | Nombre de la variable (con &) |
| variableType | string | Sí | Tipo GeneXus (Character, VarChar, Numeric, Date, DateTime, Boolean, LongVarChar, Image, GUID) |
| length | number | No | Longitud para tipos Character/Numeric |
| decimals | number | No | Decimales para tipo Numeric |

---

## ADD_ATTRIBUTE
Agrega un atributo a un objeto GeneXus.

| Parámetro | Tipo | Requerido | Descripción |
|-----------|------|-----------|-------------|
| objectName | string | Sí | Nombre del objeto |
| attributeName | string | Sí | Nombre del atributo |
| attributeType | string | No | Tipo del atributo (Character, Numeric, Date, etc.) |

---

## ADD_RULE
Agrega una regla a un objeto GeneXus.

| Parámetro | Tipo | Requerido | Descripción |
|-----------|------|-----------|-------------|
| objectName | string | Sí | Nombre del objeto |
| rule | string | Sí | Texto de la regla |

---

## CREATE_OBJECT
Crea un nuevo objeto en la KB.

| Parámetro | Tipo | Requerido | Descripción |
|-----------|------|-----------|-------------|
| name | string | Sí | Nombre del objeto |
| type | string | Sí | Tipo: Transaction, Procedure, WebPanel, Panel, SDT, Domain, DataProvider, DesignSystem, Stencil, MasterPage, API, WebComponent, Query, BC, Folder, File |
| description | string | No | Descripción del objeto |

---

## DELETE_OBJECT
Elimina un objeto de la KB (requiere confirmación).

| Parámetro | Tipo | Requerido | Descripción |
|-----------|------|-----------|-------------|
| name | string | Sí | Nombre del objeto a eliminar |

---

## SET_PROPERTY
Modifica una propiedad de un objeto.

| Parámetro | Tipo | Requerido | Descripción |
|-----------|------|-----------|-------------|
| objectName | string | Sí | Nombre del objeto |
| propertyName | string | Sí | Nombre de la propiedad (Name, Description, etc.) |
| value | string | Sí | Nuevo valor |

---

## TABLE_MANAGE_INDEX
Agrega o elimina un índice en una tabla.

| Parámetro | Tipo | Requerido | Descripción |
|-----------|------|-----------|-------------|
| tableName | string | Sí | Nombre de la tabla |
| action | string | Sí | "add" o "remove" |
| indexName | string | Sí | Nombre del índice |
| columns | string | Sí | Columnas separadas por coma |
| unique | string | No | "true" si es índice único |
