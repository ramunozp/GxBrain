<!-- skill -->
# Sintaxis GeneXus — Skill de Corrección

## Triggers
Activar cuando:
- El código tiene error de compilación por sintaxis
- "el GeneXus dice que hay un error en..."
- "corrige la sintaxis de este código"
- "el código no compila, revisa..."
- Se detecta código con keywords en minúsculas (`for each`, `endif`, `endfor`)
- Se detecta variable sin prefijo `&`
- Se detecta `Call 'Procedimiento'` → no es válido: usa `Procedimiento(parm1, ...)` o `Procedimiento.Call(parm1, ...)`
- El bloque If/For/Do While no está correctamente cerrado

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-sintaxis-rag.md`

## Secuencia de herramientas

### Caso: Corregir sintaxis en código existente
1. `check_object_exists` (objectName, objectType)
2. `get_source_part` o `get_events_part` según tipo de objeto → leer código con error
3. Aplicar correcciones según standard (ver restricciones)
4. `set_part_content` (partName: "SourcePart" para Procedure/DataProvider, "EventsPart" para WebPanel/Transaction) → escribir código corregido

### Caso: Corregir sintaxis en rules
1. `check_object_exists` (objectName, objectType)
2. `get_rules_part` → leer rules actuales
3. Corregir formato (parm multilínea, reglas con `When ... stop`)
4. `set_part_content` (partName: "RulesPart") → incluir TODAS las rules, no solo la corregida

### Caso: Verificar sintaxis antes de escribir código nuevo
1. Revisar el código a escribir contra las reglas del standard
2. Corregir en memoria antes de llamar `set_part_content` o `add_event`
3. No es necesario leer/escribir si el código aún no existe

## Restricciones críticas
- Keywords en PascalCase: `For Each`, `EndFor`, `If`, `EndIf`, `Do While`, `EndDo`, `Do Case`, `EndCase`
- Variables con prefijo `&` obligatorio: `&resultado` no `resultado`
- Llamadas a Procedures con nombre fijo: `NombreProcedure(parm1, ...)` o `NombreProcedure.Call(parm1, ...)`; con módulo, `Modulo.NombreProcedure(...)`. Si el nombre está en una variable de texto: `Call(&NombreVariable, parm1, ...)`. Los argumentos son posicionales.
- Si el último parámetro es `out:`, también se puede escribir: `&oResultado = NombreProcedure(parm1, ...)`
- Comentarios inline: solo `//` — no `#` ni `/* */` para comentarios de una línea
- Bloques If/For/Do While DEBEN cerrarse con su correspondiente EndIf/EndFor/EndDo. `Try/Catch`, `Break` y `Continue` no existen
- Strings: comillas simples `'texto'` por convención (dobles también válidas)
- NO usar punto y coma `;` al final de statements en eventos/code (sí en rules: `parm(...);`)
