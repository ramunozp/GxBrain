<!-- creado por RAMP -->
# Variable RAG — GeneXus

## Definición
Valor temporal en memoria con prefijo `&`. NO persiste en BD. Sintaxis: `&nombre (Tipo)[(longitud, decimales)]`

## Tipos primitivos
Character(n), VarChar(n), LongVarChar, Numeric(n.d) (el decimal siempre se escribe, p. ej. `Numeric(4.0)`), Boolean, Date, DateTime, Guid. Binarios y multimedia: Blob, Audio, Image, Video.

## Tipos nativos GeneXus
- &Message (Messages.Message) — no es colección
- &Messages (Messages) — el tipo ya es colección: declararla con `isCollection=false`
- Patrón: `new()` → `Id` → `Type` → `Description` → `Add()`. Add() va ÚLTIMO.

## Tipos GAM
&GAMError (GeneXus.SD.AccessManager.Error), &GAMSession (GeneXus.SD.AccessManager.Session), &GAMUser (GeneXus.SD.AccessManager.User)

## Variables estándar
- **Todos**: &Pgmname (Character(128)), &Pgmdesc (Character(256))
- **Runtime**: &Today (Date), &Time (Character(8))
- **Transaction**: &Mode (Character(3)) — valores `TrnMode.Insert` ('INS'), `TrnMode.Update` ('UPD'), `TrnMode.Delete` ('DLT'), `TrnMode.Display` ('DSP'). Comparar siempre con el nombre del enum, nunca con el literal.
- **API**: &RestMethod (HttpMethod), &RestCode (Numeric(3.0))
- **Mensajes y salida**: &Msg (Character(70)), &Output (Character(3)), &Page y &Line (Numeric(6.0), solo en procedures de reporte)
- **REST**: &RestServiceName (Character(128)) — nombre del servicio REST en ejecución
- **Error_Handler** (variables de error de base de datos y de ejecución):
  - &Err (Numeric(3.0)): código de error interno de GeneXus; &ErrMsg (Character(255)): mensaje
  - &GxDBErr (Numeric(5.0)): código de error nativo del DBMS; &GxDBTxt (Character(255)): su mensaje; &GxDbSqlState (Character(5))
  - &GxOper (Character(30)): operación de BD actual: 'Declare', 'Fetch', 'Insert', 'Update' o 'Delete'
  - &GxErrTbl (Character(30)): tabla implicada en el error, o 'N/A'
  - &GxErrOpt (Numeric(1.0)): acción tras el error: 0 = Continuar, 1 = Reintentar, 2 = Cancelar, 3 = Por defecto

## Colecciones
`&resultados (Collection of ClienteDto)` — iterar con `For &dto in &resultados`

Las colecciones tienen índice base 1 (el primer elemento es el 1). Métodos (referencia oficial):
- `&c.Count`: Numeric(4.0), solo lectura
- `&c.Add(<item>)`, `&c.AddRange(<items>[, <index>])`, `&c.Clear()`, `&c.Clone()`
- `&c.Item(<index>)`, `&c.Set(<index>, <item>)`, `&c.Remove(<index>)`, `&c.RemoveRange(<index>[, <count>])`
- `&c.IndexOf(<item>)`, `&c.LastIndexOf(<item>)`, `&c.Sort([<criterio>])`
- Inicializar: `&c = new()`

## Restricciones de variables estándar
- Declarar solo las opcionales que el objeto usa de verdad (`Today`, `Time`).
- Las variables de `Error_Handler` solo si la regla está definida.
- Las variables REST solo en objetos `API`.
- Las variables de Procedure solo en objetos `Procedure`.

## Limitaciones SDK
- Propiedad BasedOn NO disponible. Usar el tipo base del dominio directamente.
- add_variable para &Message o &Messages → usar add_sdt_variable
- &Message sin &Messages → no se puede usar .Add()
- &Message = new() obligatorio antes de Add()
- Nombres PascalCase: &NombreCliente, no &nombre_cliente
