<!-- skill -->
# Form — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "agrega un campo al formulario"
- "agrega un botón"
- "agrega una grilla / grid"
- "agrega un combo / select"
- "modifica el layout del WebPanel"
- "el WebPanel necesita un campo de tipo..."
- "agrega un checkbox / switch / slider"
- "el formulario necesita mostrar una lista"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-form-rag.md`

## Secuencia de herramientas

### Caso: Agregar un control al layout de un WebPanel
El layout de un WebPanel se escribe completo con `set_webform_content` (GXML `GxMultiForm`). Nunca con `set_part_content`.
1. `check_object_exists` (objectName, objectType="WebPanel")
2. `get_object_context` (objectName) — leer el layout actual
3. Reescribe el layout completo, incluyendo los controles que ya existen, y envíalo con `set_webform_content` (objectName, content). Ejemplo mínimo con un campo y un botón:
```
<GxMultiForm rootId="1" version="html:15.0.0;layout:17.11.0"><Form id="1" type="layout"><detail><layout>
<table controlName="T1" tableType="Responsive"><row><cell><data attribute="&amp;Nombre" labelPosition="None"/></cell></row><row><cell><action controlName="BtnGuardar" caption="Guardar" onClickEvent="'Guardar'" class="Button"/></cell></row></table>
</layout></detail></Form></GxMultiForm>
```
4. Verifica que cada `data` tenga variable o atributo y que cada `action` tenga su evento (`add_event` con el mismo nombre).

### Caso: Agregar control Edit a un WebPanel existente
1. `check_object_exists` (objectName, objectType="WebPanel")
2. `get_variables_part` → verificar si ya existe la variable vinculada al control
3. Si falta: `add_variable` (objectName, variableName, dataType, description, columnTitle)
4. `get_events_part` → revisar si ya hay lógica que use esa variable
4. `set_part_content` (objectName, objectType="WebPanel", partName="EventsPart", content) → agregar o modificar lógica del evento si es necesario

### Caso: Agregar Grid con datos dinámicos
1. `check_object_exists` (objectName, objectType="WebPanel")
2. `get_variables_part` → verificar variable Collection of SDT para el source del Grid
3. Si falta: `add_sdt_variable` (objectName, variableName, sdtName, isCollection=true, description)
4. `get_events_part` → revisar evento Start donde se cargan los datos
5. `set_part_content` (objectName, objectType="WebPanel", partName="EventsPart", content) → agregar carga de datos en Start o evento específico
6. Verificar que el Grid tenga columnas con headers definidos

### Caso: Agregar Button con evento
1. `check_object_exists` (objectName, objectType="WebPanel")
2. `get_events_part` → leer eventos actuales
3. `add_event` (objectName, objectType="WebPanel", eventName, eventCode) → agregar el evento del botón con su lógica SIN borrar eventos existentes
4. Verificar que el botón referencie el evento correcto (`onClickEvent="'NombreEvento'"` en el layout)

### Caso: Agregar ComboBox con opciones
1. `check_object_exists` (objectName, objectType="WebPanel")
2. `get_variables_part` → verificar variable vinculada al combo
3. Si falta: `add_variable` (objectName, variableName, dataType, description, columnTitle)
4. `get_events_part` → revisar si el evento Start inicializa el valor por defecto
5. `set_part_content` (partName="EventsPart", content con TODOS los eventos) → completar lógica de inicialización si aplica

## Restricciones críticas
- Todo control Edit DEBE tener variable vinculada — sin variable no captura ni muestra datos (error R1)
- Todo Button DEBE tener evento asignado — botón sin evento no hace nada (error R2)
- Grid sin columnas definidas no muestra datos (error R3)
- Usar `add_event` para agregar eventos — NUNCA sobrescribir EventsPart completo si ya tiene eventos
- ComboBox: las opciones (lista o source) deben estar definidas. Sus elementos GXML no están verificados: confirma el elemento con `describe_control` o `list_controls` antes de escribirlo.
- Variables siempre declaradas antes de usarlas en controles — verificar VariablesPart primero
