# Procedure Standard — GeneXus

> Skill de validación técnica para el subagente `gx-procedure-expert`
> Basado en el runtime real de DotNetClasses (GxClasses) y from-anywhere-to-GeneXus
> Fase Red = validación IDE | Fase Green = auto-corrección IA

---

## Rojo — Red Phase (Validación Estructural)

| # | Regla | Severidad | Descripción |
|---|-------|-----------|-------------|
| R1 | La regla `Parm()` debe tener tipado estricto con `in:/out:/inout:` | ERROR | Cada parámetro debe especificar dirección y tipo explícito |
| R2 | El formato Parm() debe ser multilinea con tab y `;` en línea aparte | WARNING | Usar formato estándar: un parámetro por línea, `);` al final |
| R3 | Los nombres de parámetros deben usar prefijos convencionales (`&p`, `&o`, `&io`) | CONVENTION | `in: &pNombre`, `out: &oResultado`, `inout: &ioContador`. Convención recomendada, no requisito del compilador |
| R4 | El Source debe incluir cabecera estándar de comentarios con bloque `/* */` | WARNING | Agregar `/*\n* Descripción del propósito y funcionamiento del objeto.\n*/` al inicio del source, antes de cualquier código |
| R5 | Los tipos de datos en Parm() deben ser explícitos | ERROR | No usar tipos implícitos; siempre definir `VarChar`, `Numeric`, `Date`, etc. |
| R6 | No debe exceder 200 líneas de código fuente | WARNING | Si excede, considerar dividir en sub-procedures |
| R7 | Parámetros `out:` de tipo SDT antes de `inout:` es práctica recomendada | WARNING | El runtime .NET genera mejor código con out antes que inout, pero no es un requisito del compilador GeneXus |
| R8 | Parámetros atributo (sin `&`) solo pueden ser `in:` | ERROR | Atributos GeneXus son de solo lectura como parámetro; `out:` e `inout:` no permiten atributos |
| R9 | El Source debe usar estructura con secciones `#Rules`, `#Variables`, `#Source` | WARNING | El formato real usa secciones. No mezclar todo en un bloque sin separación |
| R10 | Variables declaradas sin tipo se infieren por naming solo en patrones conocidos | INFO | `&Msg` → `Message`, `&Coll` → `Collection`. Fuera de estos patrones, declarar tipo explícito |
| R11 | `If` NUNCA lleva la palabra `then` | ERROR | GeneXus no es Basic/Pascal: `If <condición>` directo, cierra con `EndIf`. `If ... then` es error real de compilación (reproducido) |
| R12 | `ElseIf` NO EXISTE en GeneXus | ERROR | GeneXus lo rechaza como `Invalid attribute 'ElseIf'` (error real de compilación, reproducido dos veces). Para "else if" usar `Else` + `If` anidado, cada uno con su propio `EndIf` |

## Verde — Green Phase (Auto-Corrección Semántica)

| # | Regla de Corrección | Disparador | Acción |
|---|--------------------|------------|--------|
| C1 | Si `Parm()` está en una línea, convertirlo a multilinea | `Parm(in:&x out:&y);` | Expandir a multilinea con tabs y `in:/out:` alineados |
| C2 | Si un parámetro no tiene prefijo convencional, sugerirlo | `in: &nombre` sin prefijo | Proponer renombre a `&pNombre` (no forzar, es convención) |
| C3 | Si falta cabecera de comentarios, generarla | Source sin comentarios | Agregar `/*\n* [descripción inferida del nombre]\n*/` al inicio |
| C4 | Si parámetro `out:` SDT está sin inicializar antes del primer uso, inyectar `new()` | `out: &sdtCliente` sin `new()` | Agregar `&sdtCliente = new()` antes de su primer uso |
| C5 | Si el Source usa un bloque sin secciones, reestructurar | Source sin separación de secciones | Separar en `#Rules/#End`, `#Variables/#End`, `#Source/#End` |
| C6 | Si una variable se llama `&Message` o `&Messages`, asignar tipo correspondiente | Variable Message sin tipo | Asignar `Message` (SDT) o `Messages` (Collection of Message) |

## Referencias
- Subagente: `gx-procedure-expert`
- Runtime: DotNetClasses (GxClasses)
- RAG: `knowledge/skill/genexus-procedures.md`
- Parm RAG: `knowledge/rag/genexus-parm-rag.md`
