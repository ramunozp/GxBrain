<!-- creado por RAMP — versión comprimida: solo reglas técnicas, sin teoría -->
# Mejores Prácticas GeneXus — Reglas Técnicas

## Sintaxis — NO asumir otros lenguajes
- `If <cond>` directo, sin `then`. Cierra con `EndIf`.
- `ElseIf` NO EXISTE. Usar `Else` + `If` anidado con su propio `EndIf`.
- `For Each ... EndFor` — no es `for(...)` ni `For...Next`.
- `Do While <cond> ... EndDo` — no es `while(...){}`.
- Asignación `=`, comparación `=`. No usar `:=` ni `==`.
- Todo bloque abre y cierra con su palabra (`If`→`EndIf`, `For Each`→`EndFor`).

## Límites de la KB
- **description**: máximo 256 caracteres. Si se excede, SQL rechaza el Save() completo con error de truncado, sin indicar qué campo.
- **Nombres** (objectName, attributeName): límite configurable por modelo (default 30 chars, techo 128). Las tools lo validan en vivo.
- **Convención PK**: `<TransactionName>Id*` — AUTOMÁTICA e INMUTABLE. NUNCA la agregues ni la remuevas.

## NUNCA referenciar un objeto sin confirmar que existe
El "Mapa de la KB" solo da conteos por tipo, no nombres. Antes de `X(...)` (llamada a un Procedure) o `Prompt(X,...)`, usar `check_object_exists`. Si no existe y el flujo lo necesita, incluir `create_object` en el plan.

## Funciones numéricas reales
- Existentes: Abs, Round, Trunc, Mod, Max, Min.
- Potencia: operador `^` (NO `**`).
- Raíz cuadrada: `&x ^ 0.5` (NO existe `Sqrt`).
- Floor: `Trunc(&valor)` (NO existe `Floor`).
- Aleatorio: `Random()` sin parámetros, rango [0,1] (NO existe `Rand`).
- Numérico→texto: `Trim(Str(&numero))` (NO existe `.ToString()`).
- Texto→numérico: `Val(&texto)`.
- Unir textos: `Concat(a, b[, separador])` también es válido.

## Operadores y funciones de fecha (verificados)
- `+=` y `-=` existen. `*=`, `/=` y `^=` no son válidos: escribir `&x = &x * 2`.
- Sumar meses: `AddMth` (NO `AddMonths`). Sumar años: `AddYr` (NO `AddYears`). Diferencia: `TDiff`, en segundos (NO `DateDiff`).
- Orden descendente en `Order`: paréntesis, `Order (Campo)` (NO `Desc`).
