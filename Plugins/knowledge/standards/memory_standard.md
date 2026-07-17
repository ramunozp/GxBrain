# Memory Standard — GeneXus

> Skill de extraccion determinista para persistencia en SQL Server.
> NO depende del LLM. Las reglas se aplican sobre las acciones normalizadas.
> Fase Red = validacion de integridad | Fase Green = persistencia automatica

---

## Rojo Red Phase (Validacion de Integridad)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | La memoria debe estar inicializada antes de guardar | ERROR | memory_init debe ejecutarse primero |
| R2 | El proyecto KB debe ser unico en cada registro | ERROR | Cada fact debe tener su KbProject |
| R3 | Categoria debe ser una de las definidas | ERROR | Solo categorias validas: object_created, attribute_added, variable_added, rule_added, code_modified, auto_correction, object_deleted, object_restored |
| R4 | FactText no debe estar vacio | ERROR | Sin texto no hay hecho que persistir |

## Verde Green Phase (Extraccion y Persistencia)

Las siguientes reglas se ejecutan automaticamente sobre las acciones normalizadas por brainProcess.ts.
No requieren intervencion del LLM.

| # | Disparador | Categoria | Accion |
|---|-----------|-----------|--------|
| C1 | CREATE_OBJECT con objectType=transaction y attributes[] | object_created | Extraer: nombre, lista de atributos, cantidad. Guardar en memory_store. |
| C2 | CREATE_OBJECT con objectType=procedure y variables[] | object_created | Extraer: nombre, lista de variables. Guardar. |
| C3 | CREATE_OBJECT con objectType=sdt y fields[] | object_created | Extraer: nombre, lista de campos. Guardar. |
| C4 | CREATE_OBJECT con objectType=domain y values[] | object_created | Extraer: nombre, lista de valores. Guardar. |
| C5 | ADD_ATTRIBUTE con objectName existente | attribute_added | Extraer: nombre del atributo, tipo, objeto destino. Guardar. |
| C6 | ADD_VARIABLE con objectName existente | variable_added | Extraer: nombre de variable, tipo, objeto destino. Guardar. |
| C7 | ADD_RULE con texto parm() | rule_added | Extraer: objeto destino, parametros. Guardar. |
| C8 | UPDATE_SOURCE con cambios detectados | code_modified | Extraer: objeto destino, parte modificada. Guardar. |
| C9 | Green Phase C1-C6 aplicada en cualquier sub-agente | auto_correction | Extraer: descripcion de la correccion, objeto. Guardar. |
| C10 | ELIMINAR con backup exitoso en recycle bin | object_deleted | Extraer: nombre, tipo, ruta del backup. Guardar. |
| C11 | RESTAURAR exitoso desde recycle bin | object_restored | Extraer: nombre, tipo. Guardar. |

## Categorias que NO se persisten

- Saludos del usuario ("hola", "gracias", "buenas")
- Preguntas conceptuales sin acciones asociadas
- Comandos de configuracion (/tono, /es, /en)
- Errores del MCP sin acciones generadas
- Consultas de sintaxis via get_coding_standard

## Referencias
- Subagente: `gx-memory-expert`
- Implementacion: `oMCP/src/modules/memoryService.ts`
- Educativo: `knowledge/skill/genexus-memory.md`
