<!-- creado por RAMP -->
---
depends_on: [genexus-transaction-rag.md, genexus-attribute-rag.md]
---
# Rules RAG — GeneXus

Referencia de sintaxis real de las reglas de GeneXus (sección `#Rules`), verificada contra los snippets oficiales del IDE y confirmada contra la wiki oficial (wiki.genexus.com) — no por conocimiento general. Regla base: el parámetro que recibe un atributo/variable es SIEMPRE un identificador real de la KB, nunca un literal booleano (`True`/`False`) ni una expresión inventada.

## Condiciones (`If <condition>`)

Varias reglas aceptan `If <condition>`. Los corchetes `[...]` en la sintaxis significan que `If` es **SIEMPRE opcional** — no lo uses a menos que la regla deba aplicarse condicionalmente.

Una `<condition>` es una expresión GeneXus estándar que evalúa a verdadero o falso, construida **únicamente** con:
- Atributos y variables que **existen en la KB** (confirmados con tools de lectura)
- Operadores de comparación: `=`, `<>`, `<`, `>`, `<=`, `>=`
- Operadores lógicos: `and`, `or`, `not`
- Funciones estándar: `IsEmpty()`, `IsNull()`, `Today()`, `Now()`, `Year()`, `Month()`, `Day()`, `Str()`, `Val()`, `Trim()`, `Len()`
- Constantes: números, strings entre comillas simples (`'VALOR'`), `true`, `false`

**`&Mode`** — variable estándar de las Transactions (`Character(3)`, enumeración `TrnMode`). Valores:
- `TrnMode.Insert` = `'INS'` (alta)
- `TrnMode.Update` = `'UPD'` (modificación)
- `TrnMode.Delete` = `'DLT'` (eliminación)
- `TrnMode.Display` = `'DSP'` (consulta)

Para condicionar una regla por modo de transacción, usa el nombre del enum: `If &Mode = TrnMode.Update;`, `If &Mode <> TrnMode.Insert;`. Fuente: [Ref-Reglas].

Ejemplos válidos: `If &Monto > 1000;`, `If CustomerCategoryId = 1;`, `If &Mode = TrnMode.Update;`, `If Not IsEmpty(Descripcion) and CustomerActive = true;`.

## Control de data entry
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
| Serial | `Serial(<attribute1>, <attribute2>, <step>);` | Numera automáticamente un nivel hijo; attribute2 está en el nivel inmediato superior. Ver «Serial» abajo. |

## Mensajes y validación
| Regla | Sintaxis | Descripción |
|---|---|---|
| Error | `Error(<errorMessage>, <messageCode>) If <condition> On <eventName>;` | Muestra un mensaje de ERROR (bloquea el guardado) si la condición es verdadera. `messageCode` y `On <eventName>` opcionales. |
| Message (Msg) | `Msg(<warningMessage>, <messageCode>) If <condition> On <eventName>;` | Muestra un mensaje de ADVERTENCIA (no bloquea) si la condición es verdadera. |
| RefMsg | `RefMsg(<message>, <attribute...>);` | Reemplaza el mensaje default de GeneXus cuando falla un chequeo de integridad referencial sobre esos atributos FK. |

### Errores comunes (no hacer)
- Pasar un literal booleano como parámetro: `NoAccept(True)`, `Error(True)`, etc. — inválido. El primer parámetro siempre es un atributo/variable real de la KB.
- Inventar condiciones con pseudo-funciones que no existen en GeneXus. `<condition>` DEBE usar únicamente atributos/variables reales y los operadores/funciones documentados en la sección "Condiciones". Si no encuentras un atributo/variable que exprese lo que necesitas, es que no existe — no lo inventes.
- Confundir `Error` (bloquea) con `Msg` (solo avisa) — son reglas distintas, no intercambiables.
- **Traducir o inventar nombres de atributos.** Usa SIEMPRE el nombre exacto que devuelve `get_transaction_attributes`. `NumeroTarjeta` no es `TarjetaPAN`, `Cvv` no es `TarjetaCVV`, `MesVencimiento` no es `VencimientoMes`. Si el nombre real no coincide con lo que esperabas, usa el nombre real igual — no lo "corrijas".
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

## Cuándo se dispara cada regla (Transaction)

Respuesta corta: una regla se evalúa por dependencia de datos y, si lleva `on <evento>`, en ese evento. `Default` corre solo en Insert y no reescribe valores guardados.

Fuentes (entre corchetes; URL completa en la lista de abajo):
- [6850] https://docs.genexus.com/en/wiki?6850,Default+rule · [6847] https://docs.genexus.com/en/wiki?6847,Assignment+rule
- [6868] https://docs.genexus.com/en/wiki?6868 (sintaxis, actualizada 29 may 2023) · [6840] https://docs.genexus.com/en/wiki?6840,Category%3ATriggering+events+for+rules+in+Transactions
- [6866] https://docs.genexus.com/en/wiki?6866,Serial+rule · [6872] https://docs.genexus.com/en/wiki?6872,GetOldValue+Method (comunidad)
- [8282] https://docs.genexus.com/en/wiki?8282,AfterValidate+Triggering+event · [8284] https://docs.genexus.com/en/wiki?8284,After+Action+Triggering+event · [8324] https://docs.genexus.com/en/wiki?8324,After+Attribute+function
- [T1-Árbol], [T2-Reglas]: PDF de training.genexus.com («evaluation-tree-of-triggering-of-rules-and-formulas» y «rules-definition», pdf-6103716)
- [Ref-Reglas]: referencia oficial de GeneXus sobre reglas, variables estándar (`TrnMode`) y Business Component. [Ref-Comandos]: referencia oficial de comandos (`Commit`, `Rollback`, `Call`).

### Disparo por dependencia de datos
- Una regla se evalúa cuando tiene los datos que necesita, no en el orden en que está escrita. [T1-Árbol, p. 8].
- Cuando cambia un atributo, se vuelven a ejecutar las reglas que dependen de él: «every time an attribute value is updated, all the rules and formulas that depend on this attribute … are executed». [T1-Árbol, p. 12].
- Sin cambio en la dependencia no hay recálculo: en Update, una fórmula cuyo origen no se tocó no se recalcula. [T1-Árbol, p. 10].
- Condicionar por modo: `if insert`, `if update`, `if delete`; una asignación sin condición corre en insert y en update. [T2-Reglas, «Assignment Rules»].

### Default
Sintaxis: `Default(<att o &var>, <expresión>);`; el tipo de la expresión debe coincidir con el del atributo. [6850]
- «the rule is triggered only when the Transaction is executed in Insert mode.» — solo en Insert. [6850]
- «the attribute already has a stored value, and the objective of this rule is not to rewrite it.» — no reescribe registros guardados. [6850]
- Ejemplo de la página: «The end user can modify the suggested date.» — el usuario puede cambiar el valor sugerido; para impedirlo la página usa `Noaccept(CustomerAddedDate);`. [6850]
- En Procedure y Web Panel solo inicializa variables al empezar el programa. [6850]
- Depende de `&Today` y del modo Insert; aparece al abrir la pantalla en Insert. [T1-Árbol, p. 8].
- No está documentado si `Default` se vuelve a evaluar al cambiar un atributo inferido por FK, ni qué pasa si el usuario digita otro valor después de la inicialización.

### Asignación (`<att> = <expresión> if <condición>;`)
- Ejemplo de la página: `CustomerAddedDate = today() if insert;`; la condición admite `and`, `or`, `not`. [6847]
- `<att> = <expresión> if insert;` corre solo al insertar. [T2-Reglas, «Assignment Rules»].
- Una asignación sin condición se ejecuta en insert y en update. [T2-Reglas, «Assignment Rules»].
- Si la expresión depende de otros atributos, se re-ejecuta cuando cambia ese dato. [T1-Árbol, p. 12].
- `NoAccept(<att>);` sin `if` se aplica siempre. [T2-Reglas, «Disabling a field/attribute»].

### Cláusula `dependencies`
Sintaxis: `<RuleName> [if <condition>] [on <event1>,...,<eventN>] [level <Att1>,...,<AttN>] [dependencies <Att1>;...;<AttN>|<&var1>;...;<&varN>];` [6868]
- Va al final de la regla, antes del `;`; la lista de atributos o variables va separada por `;`.
- «the Dependencies clause is used to indicate attributes and/or variables that once their values are obtained, the rule will be triggered». [6868]
- [6868] no trae ejemplo con `dependencies`. No está documentado si la regla se vuelve a disparar al cambiar esas dependencias otra vez, ni si respeta un valor digitado. Probar en la KB.

### Sufijo `on <evento>`
Sintaxis general: `[regla] [if <condición>] [on <evento>];` [6840]
Eventos listados en [6840]: BeforeValidate, BeforeInsert, BeforeUpdate, BeforeDelete, BeforeComplete, AfterValidate, AfterInsert, AfterUpdate, AfterDelete, AfterLevel `<Level>`, AfterComplete. La página no describe el momento de cada uno; lo que sigue sí está en las fuentes citadas.
- `AfterValidate`: «immediately before the instance is physically saved». [8282].
- `A = B * C On AfterInsert, AfterUpdate;` es el ejemplo de After Action; «The After(Insert), After(Update) and After(Delete) functions are maintained for backward compatibility». [8284]
- `AfterLevel <Level>`: `Proc2(ClientId) On AfterLevel Level ClientPhoneId;` es el ejemplo de la sintaxis. [6868]
- Cada evento tiene su propio árbol de evaluación; si varias reglas comparten evento se ordenan por sus dependencias. [T1-Árbol, p. 25].
- Una regla `Error` condicionada a un evento debe llevar el mismo evento que la regla de la que depende. [T1-Árbol, p. 25].
- `AfterValidate`: después de la confirmación del usuario y antes de las operaciones CRUD [Ref-Reglas].
- `BeforeComplete`: justo antes de completar la LUW. `AfterComplete`: después de que la LUW termina y confirma (commit) [Ref-Reglas].
- `AfterComplete` y la ejecución de `After Trn` (evento de la Transaction): el evento se activa después del Commit; si hay reglas `AfterComplete`, se ejecutan antes [docs.genexus.com 8045].

### Ejecución en pantalla y en servidor
- Las reglas se validan en el cliente (pantalla, para la experiencia de usuario) y otra vez en el servidor al confirmar. [T2-Reglas, «Some controls in the customer entry»].
- El servidor tiene el control final de la base de datos; el cliente puede desactivarse, el servidor no. [T2-Reglas].

### Valor propuesto desde otra tabla que el usuario puede ajustar
Caso de referencia (nombres genéricos): `Trn(TrnId, TrnProductoId, TrnPrecio)`. `TrnPrecio` se guarda en la línea de la Transaction; `ProductoPrecio` es el atributo inferido de `Producto` a través de la FK `TrnProductoId`. Se quiere que al elegir el producto se proponga `ProductoPrecio` en `TrnPrecio` y que el usuario pueda cambiarlo.

Regla a escribir primero: `Default(TrnPrecio, ProductoPrecio);`. El inferido (`ProductoPrecio`) tiene que estar en el mismo nivel de la estructura; si falta, GeneXus rechaza la regla con `src0236`. La página oficial documenta que el valor inicial puede cambiarlo el usuario y que no reescribe datos guardados. [6850]

Prueba corta en la KB (3 pasos):
1. Insert: elegir el producto en una línea nueva. ¿Aparece el precio?
2. En la misma línea, cambiar el producto. ¿Se actualiza el precio?
3. Digitar otro precio, guardar y reabrir. ¿Se conserva?

Si el paso 1 o 2 falla, usar la forma con dependencias de [6868]: `TrnPrecio = ProductoPrecio if Insert dependencies TrnProductoId;`. La sintaxis viene de [6868]; no hay ejemplo oficial de esta combinación, así que es no verificado hasta probarla. La forma `if Insert and after(TrnProductoId)` está marcada como reemplazada por la cláusula `dependencies` desde GeneXus 8.0. [8324]

No documentado: si `Default` se re-evalúa al cambiar la FK, y si una asignación con `dependencies` pisa un precio digitado. Lo resuelve la prueba anterior.

### Valor anterior (`GetOldValue`)
- Forma que GeneXus acepta en reglas y en Business Component: `<Att>.GetOldValue()`. La forma de función `GetOldValue(<Att>)`, que aparece en ejemplos de la comunidad, se rechaza: `src0294 Unknown function 'GetOldValue'`.
- Devuelve el último valor guardado del atributo [6872]. Ejemplo: `Error('Ya está cerrado') if Update and TrnEstado.GetOldValue() = Estado.Cerrado;`
- Con `on AfterValidate` devuelve el valor nuevo [6872]: para comparar con el anterior, no uses ese evento.
- Para mostrarlo en un mensaje, guárdalo antes en una variable: `&Anterior = TrnNombre.GetOldValue() on AfterUpdate;` [6872].

### Serial
- `Serial(<att1>, <att2>, <step>);` «Numbers a Transaction object's second, third, or another nested level, automatically.» [6866]
- `att1` es el atributo que se numera en el nivel hijo; `att2` debe estar «in the structure level that is immediately above the attribute you wish to autonumber». [6866]
- Se ejecuta en pantalla y otra vez en el servidor. [T2-Reglas].

### Commit on Exit
- Es una propiedad de configuración del entorno (`CommitOnExit = "Yes"`). Con valor `No`, el código debe llamar `Commit` explícitamente [Ref-Comandos].
- Procedure llamado desde una regla de la Transaction: para que todo se guarde o se deshaga junto, no pongas `Commit` en su código y deja su propiedad Commit on Exit en `No`. Ejemplo oficial de llamada en una regla: `Proc2(ClientId) On AfterLevel Level ClientPhoneId;` [6868].

### Llamar un Procedure desde una regla
- No verificado. La referencia de reglas no define una regla de llamada, y la llamada estática `Nombre(args)` [Ref-Comandos] es sintaxis de código. Probar en la KB antes de usarla en `on <evento>`.

## Reglas en un Business Component

### ¿`NoAccept` impide asignar el atributo desde un Business Component?
La página oficial dice: «If user input cannot be disabled (Business Component, iSeries, for example), then that input value is ignored.» Es decir, en un Business Component el valor ingresado para un atributo con `NoAccept` (cuando se cumple su condición) se ignora. Excepción de la misma página: «NoAccept rule over Primary Keys does not apply to Business Components methods (Load, Insert, Update, InsertOrUpdate).» La página también dice que con `NoAccept` se puede asignar el valor con otra regla.
Fuente: https://docs.genexus.com/en/wiki?6856,NoAccept+rule

### Reglas que no se ejecutan en un Business Component
Se ejecutan todas las reglas de la Transaction excepto:
- Las que incluyen interfaz de usuario (ejemplo de la página: `Customer.call()`).
- Las que no aplican: `Parm`, `Prompt`, `NoPrompt`, `Color`, `Accept`.

Si una de ellas está en una Transaction usada como Business Component aparece el mensaje de especificación `SPC0097 Rule <Rule> does not apply to Business Component`.
Fuente: https://docs.genexus.com/en/wiki?2280,Transaction+rules+when+executed+as+Business+Component

### Limitar una regla al Business Component o a la pantalla web
- `[BC]`: la regla solo se ejecuta como Business Component.
- `[WEB]`: solo cuando la Transaction corre en ambiente web con su formulario, no como Business Component.

```
[BC] Default(InvoiceDate, &today);

[BC]
{
     rule1;
     rule2;
}
```
Fuente: https://docs.genexus.com/en/wiki?2280,Transaction+rules+when+executed+as+Business+Component

## Fuente
Snippets oficiales del IDE GeneXus 18U14 (`Snippets/*.snippet`), uno por regla — mismo mecanismo que usa el propio editor para autocompletar. NoAccept, además, cruzada y confirmada contra la wiki oficial (docs.genexus.com/en/wiki?6856,NoAccept+rule).

Existe una regla `AllowNulls` en GeneXus (permite nulos en FK compuestas) pero se sacó de esta tabla a propósito: el snippet oficial del IDE para esa regla tiene un error de copiado (el código embebido es el de `Accept`, no el de `AllowNulls`), y no se consiguió una fuente viva que confirme su sintaxis real. Antes de documentarla hay que verificarla contra la ayuda oficial de GeneXus.
