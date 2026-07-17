# Variable Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-variable-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

> **Importante:** `Messages` y `Messages.Message` son tipos **built-in** (nativos, incluidos en el runtime de GeneXus).
> Su definicion oficial esta en `nexa/references/common-collections.md` (genexuslabs/genexus-skills).

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Toda variable debe tener nombre con prefijo `&` | ERROR | Sin `&` no es una variable GeneXus valida |
| R2 | El tipo debe ser compatible con las operaciones realizadas | ERROR | `Messages` no soporta operaciones aritmeticas |
| R3 | `&Message` debe declararse como `Messages.Message, GeneXus.Common` | WARNING | Tipo built-in (nativo) del SDT Message |
| R4 | `&Messages` debe declararse como `Messages, GeneXus.Common` | WARNING | Coleccion built-in (nativa) de Message |
| R5 | `&Message` y `&Messages` deben declararse juntas | WARNING | Ambas se usan juntas |
| R6 | Variables no declaradas en el codigo deben auto-crearse | WARNING | Referencia a `&var` sin declaracion previa |
| R7 | Los nombres deben ser PascalCase sin prefijo `&` | WARNING | `&NombreCliente` correcto, `&nombre_cliente` incorrecto |
| R8 | ADD_VARIABLE `&Message` con tipo VARCHAR u otro incorrecto es ERROR | ERROR | Debe ser `Messages.Message, GeneXus.Common` |
| R9 | ADD_VARIABLE `&Messages` con tipo VARCHAR u otro incorrecto es ERROR | ERROR | Debe ser `Messages, GeneXus.Common` |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si `&Message` o `&Messages` aparecen en source y no existen, crearlas | Referencia a Message/Messages sin declaracion | Agregar ADD_VARIABLE para &Message (Messages.Message, GeneXus.Common) y &Messages (Messages, GeneXus.Common) |
| C2 | Si una variable se usa en operacion aritmetica pero es Messages, corregir tipo a NUMERIC | Messages usado en operacion | Cambiar tipo a NUMERIC y agregar Message+Messages aparte |
| C3 | Si una variable no tiene `&`, agregarlo automaticamente | `resultado` sin `&` | Renombrar a `&resultado` |
| C4 | Si ADD_VARIABLE &Message tiene tipo incorrecto (VARCHAR, etc), corregir | VariableType no es `Messages.Message, GeneXus.Common` | Corregir a `Messages.Message, GeneXus.Common` |
| C5 | Si ADD_VARIABLE &Messages tiene tipo incorrecto (VARCHAR, etc), corregir | VariableType no es `Messages, GeneXus.Common` | Corregir a `Messages, GeneXus.Common` |

## Referencias
- Subagente: `gx-variable-expert`
- Fuente oficial: `nexa/references/common-collections.md` (genexuslabs/genexus-skills)
- Constitution: `knowledge/constitution.md`
