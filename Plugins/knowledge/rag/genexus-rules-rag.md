<!-- creado por RAMP -->
---
depends_on: [genexus-transaction-rag.md, genexus-attribute-rag.md]
---
# Rules RAG — GeneXus

Referencia de sintaxis real de las reglas de GeneXus (sección `#Rules`), verificada contra los snippets oficiales del propio IDE (`C:\GeneXus\18U14\Snippets\*.snippet`) y confirmada contra la wiki oficial (wiki.genexus.com) — no por conocimiento general. Regla base: el parámetro que recibe un atributo/variable es SIEMPRE un identificador real de la KB, nunca un literal booleano (`True`/`False`) ni una expresión inventada.

## Condiciones (`If <condition>`)

Varias reglas aceptan `If <condition>`. Los corchetes `[...]` en la sintaxis significan que `If` es **SIEMPRE opcional** — no lo uses a menos que la regla deba aplicarse condicionalmente.

Una `<condition>` es una expresión GeneXus estándar que evalúa a verdadero o falso, construida **únicamente** con:
- Atributos y variables que **existen en la KB** (confirmados con tools de lectura)
- Operadores de comparación: `=`, `<>`, `<`, `>`, `<=`, `>=`
- Operadores lógicos: `and`, `or`, `not`
- Funciones estándar: `IsEmpty()`, `IsNull()`, `Today()`, `Now()`, `Year()`, `Month()`, `Day()`, `Str()`, `Val()`, `Trim()`, `Len()`
- Constantes: números, strings entre comillas simples (`'VALOR'`), `true`, `false`

**`&Mode`** — variable de sistema disponible en **todas las Transactions**. Indica el modo actual:
- `'INS'` = Insert (alta)
- `'UPD'` = Update (modificación)
- `'DLT'` = Delete (eliminación)

Para condicionar una regla por modo de transacción, usá `&Mode`: `If &Mode = 'UPD';`, `If &Mode <> 'INS';`.

Ejemplos válidos: `If &Monto > 1000;`, `If CustomerCategoryId = 1;`, `If &Mode = 'UPD';`, `If Not IsEmpty(Descripcion) and CustomerActive = true;`.

## Control de data entry
| Regla | Sintaxis | Descripción |
|---|---|---|
| NoAccept | `NoAccept(<attOrVar>) [If <condition>] [On <evento>];` | Deshabilita el campo impidiendo que el usuario modifique su valor. Sin `If`: aplica siempre, bloqueando cualquier entrada. Con `If <condition>`: aplica solo cuando la condición (ver sección "Condiciones") es verdadera. El `If` solo es válido en Transaction. |
| Regla | Sintaxis | Descripción |
|---|---|---|
| NoAccept | `NoAccept(<attOrVar>) [If <condition>] [On <evento>];` | El atributo/variable NO acepta valores ingresados por el usuario (se deshabilita). `If`/`On` opcionales — el `If` condicional solo es válido en Transaction, no en WebPanel/Panel/WorkPanel. |
| Hidden | `Hidden(<attOrVar>);` | El atributo/variable se incluye en el Grid pero no se muestra. |
| NoRead | `NoRead(<attribute>);` | Evita la lectura del atributo (bloquea caminos de navegación no deseados). |
| NoPrompt | `NoPrompt(<attribute...>);` | Evita el browse/selección de valores para una clave. |
| NoConfirm | `NoConfirm(<attribute>);` | Evita la confirmación de data entry en ese nivel. |
| Update | `Update(<attribute...>);` | Permite editar atributos que no están en ninguna tabla base de la transacción (tabla extendida). |

## Valores por defecto / asignación
| Regla | Sintaxis | Descripción |
|---|---|---|
| Default | `Default(<attOrVar>, <expression>);` | Asigna un valor por defecto al insertar. El atributo NO puede ser una fórmula. |
| Default_mode | `Default_mode(<action>, <attribute>);` | Fija el modo por defecto: `INS`, `UPD` o `DLT`. `<attribute>` indica el nivel (si se omite, el primer nivel). |
| Equal | `Equal(<attribute>, <expression>);` | Asigna un valor en modo insert; en modo update/delete actúa como filtro. |
| Assignment | `<attOrVar> = <expression> If <condition>;` | Asigna el valor de una fórmula/expresión a un atributo o variable. |

## Aritméticas
| Regla | Sintaxis | Descripción |
|---|---|---|
| Add | `Add(<attribute1>, <attribute2>) If <condition>;` | Suma attribute1 a attribute2. |
| Subtract | `Subtract(<attribute1>, <attribute2>) If <condition>;` | Resta attribute1 de attribute2. |
| Serial | `Serial(<attribute1>, <attribute2>, <step>);` | Numeración serial: incrementa attribute1 desde attribute2 en pasos de `step`. |

## Mensajes y validación
| Regla | Sintaxis | Descripción |
|---|---|---|
| Error | `Error(<errorMessage>, <messageCode>) If <condition> On <eventName>;` | Muestra un mensaje de ERROR (bloquea el guardado) si la condición es verdadera. `messageCode` y `On <eventName>` opcionales. |
| Message (Msg) | `Msg(<warningMessage>, <messageCode>) If <condition> On <eventName>;` | Muestra un mensaje de ADVERTENCIA (no bloquea) si la condición es verdadera. |
| RefMsg | `RefMsg(<message>, <attribute...>);` | Reemplaza el mensaje default de GeneXus cuando falla un chequeo de integridad referencial sobre esos atributos FK. |

### Errores comunes (no hacer)
- Pasar un literal booleano como parámetro: `NoAccept(True)`, `Error(True)`, etc. — inválido. El primer parámetro siempre es un atributo/variable real de la KB.
- Inventar condiciones con pseudo-funciones que no existen en GeneXus. `<condition>` DEBE usar únicamente atributos/variables reales y los operadores/funciones documentados en la sección "Condiciones". Si no encontrás un atributo/variable que exprese lo que necesitás, es que no existe — no lo inventes.
- Confundir `Error` (bloquea) con `Msg` (solo avisa) — son reglas distintas, no intercambiables.
- **Traducir o inventar nombres de atributos.** Usá SIEMPRE el nombre exacto que devuelve `get_transaction_attributes`. `NumeroTarjeta` no es `TarjetaPAN`, `Cvv` no es `TarjetaCVV`, `MesVencimiento` no es `VencimientoMes`. Si el nombre real no coincide con lo que esperabas, usá el nombre real igual — no lo "corrijas".
- **Poner comentarios con `/* */` o en la misma línea que la regla.** Los comentarios en `#Rules` van con `//` en una línea separada ANTES de la regla. Formato correcto:
```
// Protege el PAN contra modificación posterior al alta.
NoAccept(NumeroTarjeta) if not Insert;
```
Formato INCORRECTO: `/* comentario */ NoAccept(X) if not Insert;` — mezclar `/* */` con reglas en la misma línea rompe el parser de GeneXus, y los nombres de atributo deben ser los reales de la KB.

## Integridad referencial
| Regla | Sintaxis | Descripción |
|---|---|---|
| NoCheck | `NoCheck(<attribute...>);` | Evita el chequeo de integridad referencial de las FK formadas por esos atributos. |
| RefCall | `RefCall('<pgm_name>', <parameters>);` | Llama a un programa cuando falla el chequeo de integridad referencial. |

## Navegación / UI
| Regla | Sintaxis | Descripción |
|---|---|---|
| Color | `Color(<GXColor>, <attOrVar>) If <condition>;` | Aplica un color de display/accept a un atributo o variable. |
| Order | `Order(<attribute>);` | Establece el orden de la tabla base de un Panel. |
| Search | `Search(<condition>);` | Fija una condición de posicionamiento para el grid. |
| Workfile_lines | `Workfile_lines(<maxLine>);` | Fija el tamaño máximo (líneas) del grid del panel. |
| Prompt | `Prompt('<pgm_name>', <parameters>) On <control>;` | Llama a un programa/panel que muestra valores posibles para un atributo. |

## Llamadas externas / batch
| Regla | Sintaxis | Descripción |
|---|---|---|
| Call | `Call('<Usr-Pgm>', <parameters>) If <condition> On <eventName>;` | Llama a una rutina externa u objeto GeneXus. |
| Submit | `Submit('<pgm_name>', <submitParams>) If <condition>;` | Procesa un job en modo batch. |
| Error_handler | `Error_handler('<subName>');` | Subrutina que maneja errores de base de datos en tiempo de ejecución. |
| Exception_handler | `Exception_handler('<subName>');` | Subrutina que maneja excepciones en tiempo de ejecución. |
| Output_file | `Output_file(<fileName>, '<format>');` | Formato de archivo de salida: `GXR`, `RTF`, `XML`, `PDF` o `TXT`. |
| Printer | `Printer(<printerFile>, '<type>');` | Archivo/forma de impresora a usar. |

## Parámetros
| Regla | Sintaxis | Descripción |
|---|---|---|
| Parm | `Parm(<attOrVar>);` | Declara los parámetros que recibe el objeto GeneXus. Prefijos opcionales `in:`/`out:`/`inout:` por parámetro. |

## Fuente
Snippets oficiales del IDE GeneXus 18U14 (`Snippets/*.snippet`), uno por regla — mismo mecanismo que usa el propio editor para autocompletar. NoAccept, además, cruzada y confirmada contra la wiki oficial (docs.genexus.com/en/wiki?6856,NoAccept+rule).

Existe una regla `AllowNulls` en GeneXus (permite nulos en FK compuestas) pero se sacó de esta tabla a propósito: el snippet oficial del IDE para esa regla tiene un error de copiado (el código embebido es el de `Accept`, no el de `AllowNulls`), y no se consiguió una fuente viva que confirme su sintaxis real. Antes de documentarla hay que verificarla contra la ayuda oficial de GeneXus.
