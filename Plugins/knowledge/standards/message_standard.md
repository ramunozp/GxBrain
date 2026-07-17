# Message Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-message-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

> **Importante:** `Messages` y `Messages.Message` son tipos **built-in** (nativos, incluidos en el runtime de GeneXus).
> Su estructura es fija e inmodificable. Los **3 campos son requeridos**.

## Declaracion de variables (oficial GeneXus Labs)

| Variable | Tipo | Definicion |
|----------|------|-----------|
| `&Messages` | `Messages, GeneXus.Common` | Coleccion built-in (nativa) de `Messages.Message` |
| `&Message` | `Messages.Message, GeneXus.Common` | Elemento individual del SDT Message |

## Estructura del tipo `Messages.Message` (built-in, nativo de GeneXus)

| Campo | Tipo | Requerido | Default si no se especifica |
|-------|------|-----------|-----------------------------|
| `Id` | `VarChar(128)` | Si | `!"MSG-001"` (prefijo `!` = non-translatable) |
| `Type` | `MessageTypes, GeneXus.Common` | Si | `MessageTypes.Info` |
| `Description` | `VarChar(256)` | Si | `"Operacion completada"` |

## Valores de `MessageTypes`

| Valor | Uso |
|-------|-----|
| `MessageTypes.Error` | Error |
| `MessageTypes.Warning` | Advertencia |
| `MessageTypes.Info` | Informacion |
| `MessageTypes.Debug` | Depuracion |

---

## Type Registry

| VariableType | eDBType | IsCollection |
|-------------|---------|--------------|
| `Messages.Message, GeneXus.Common` | `GX_SDT` | `false` |
| `Messages, GeneXus.Common` | `GX_EXTERNAL_OBJECT` | `false` |

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | `msg('texto')` solo muestra mensaje temporal, no agrega a coleccion Messages | ERROR | No confundir msg() con Messages.Add() |
| R2 | Para agregar a Messages: `&Message = new()` + asignar Id, Type, Description + `&Messages.Add(&Message)` | ERROR | Los 3 campos son requeridos |
| R2b | `&Messages = new()` inicializa la coleccion (opcional segun contexto) | WARNING | Solo la coleccion recibe new(), no el elemento individual |
| R2c | El elemento a agregar debe ser `Messages.Message`, no cualquier variable | ERROR | `&Messages.Add(&HolaMundo)` falla si &HolaMundo no es Messages.Message |
| R3 | `&Message` debe ser de tipo `Messages.Message, GeneXus.Common` (built-in, nativo de GeneXus) | ERROR | No VARCHAR ni Numeric |
| R4 | `&Messages` debe ser de tipo `Messages, GeneXus.Common` (coleccion built-in, nativa de GeneXus) | ERROR | No es array simple |
| R5 | `Id` es `VarChar(128)` con prefijo `!`, `Type` es `MessageTypes, GeneXus.Common`, `Description` es `VarChar(256)` | WARNING | **Respetar** los tipos built-in (nativos) oficiales |
| R6 | Si un campo no tiene valor, asignar el default de la tabla de arriba | WARNING | Id → !"MSG-001", Type → MessageTypes.Info, Description → texto del mensaje |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si se usa `msg()` para informacion estructurada, convertir a Messages.Add() con los 3 campos | `msg()` con datos dinamicos | Reemplazar por bloque Message/Messages con Id, Type, Description |
| C2 | Si falta `&Message = new()` antes de `&Messages.Add()`, agregarlo | Add sin New | Insertar `&Message = new()` antes de Add |
| C3 | Si `&Message` no esta declarado, crearlo como tipo `Messages.Message, GeneXus.Common` | Variable Message faltante | ADD_VARIABLE para &Message (Messages.Message, GeneXus.Common) y &Messages (Messages, GeneXus.Common) |
| C4 | Si falta algun campo (Id, Type o Description), asignar su valor default | Campo sin asignar | Id=!"MSG-001", Type=MessageTypes.Info, Description=texto dinamico |

## Referencias
- Subagente: `gx-message-expert`
- Fuente oficial: `nexa/references/common-collections.md` (genexuslabs/genexus-skills)
- Constitution: `knowledge/constitution.md`
