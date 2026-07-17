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
- Se detecta `Call Procedimiento()` en lugar de `Call 'Procedimiento'`
- El bloque If/For/Try no está correctamente cerrado

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-sintaxis-rag.md`

## Secuencia de herramientas

### Caso: Corregir sintaxis en código existente
1. `check_object_exists` (objectName, objectType)
2. `get_source_part` o `get_events_part` según tipo de objeto → leer código con error
3. Aplicar correcciones según standard (ver restricciones)
4. `set_part_content` → escribir código corregido

### Caso: Corregir sintaxis en rules
1. `check_object_exists` (objectName, objectType)
2. `get_rules_part` → leer rules actuales
3. Corregir formato (parm multilínea, reglas con `When ... stop`)
4. `set_part_content` (part: "rules") → incluir TODAS las rules, no solo la corregida

### Caso: Verificar sintaxis antes de escribir código nuevo
1. Revisar el código a escribir contra las reglas del standard
2. Corregir en memoria antes de llamar `set_part_content` o `add_event`
3. No es necesario leer/escribir si el código aún no existe

## Validación obligatoria
Aplicar `knowledge/standards/syntax_standard.md` — Fase Red antes de escribir, Fase Green si GeneXus rechaza.

## Restricciones críticas
- Keywords en PascalCase: `For Each`, `EndFor`, `If`, `EndIf`, `Try`, `EndTry`, `Do Case`, `EndCase`
- Variables con prefijo `&` obligatorio: `&resultado` no `resultado`
- Llamadas a Procedures: `Call 'NombreProcedure'` no `NombreProcedure()`
- Comentarios inline: solo `//` — no `#` ni `/* */` para comentarios de una línea
- Bloques If/For/Try DEBEN cerrarse con su correspondiente EndIf/EndFor/EndTry
- Strings: comillas simples `'texto'` por convención (dobles también válidas)
- NO usar punto y coma `;` al final de statements en eventos/code (sí en rules: `parm(...);`)
