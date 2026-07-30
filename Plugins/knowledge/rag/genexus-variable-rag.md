<!-- creado por RAMP -->
# Variable RAG — GeneXus

## Definición
Valor temporal en memoria con prefijo `&`. NO persiste en BD. Sintaxis: `&nombre (Tipo)[(longitud, decimales)]`

## Tipos primitivos
Character(n), Numeric(n,d), Boolean, Date, DateTime, GUID

## Tipos nativos GeneXus
- &Message (Messages.Message) — no es colección
- &Messages (Messages) — es colección
- Patrón: `new()` → `Id` → `Type` → `Description` → `Add()`. Add() va ÚLTIMO.

## Tipos GAM
&GAMError (GeneXus.SD.AccessManager.Error), &GAMSession (GeneXus.SD.AccessManager.Session), &GAMUser (GeneXus.SD.AccessManager.User)

## Variables estándar
- **Todos**: &Pgmname (Character(128)), &Pgmdesc (Character(256))
- **Runtime**: &Today (Date), &Time (Character(8))
- **Transaction**: &Mode (Character(3)) — TrnMode.Insert/Update/Delete/Display
- **API**: &RestMethod (HttpMethod), &RestCode (Numeric(3.0))
- **Error_Handler**: &Err, &ErrMsg, &GxDBErr, &GxDBTxt, &GxDbSqlState, &GxOper, &GxErrTbl, &GxErrOpt

## Colecciones
`&resultados (Collection of ClienteDto)` — iterar con `For &dto in &resultados`

## Limitaciones SDK
- Propiedad BasedOn NO disponible. Usar el tipo base del dominio directamente.
- add_variable para &Message o &Messages → usar add_sdt_variable
- &Message sin &Messages → no se puede usar .Add()
- &Message = new() obligatorio antes de Add()
- Nombres PascalCase: &NombreCliente, no &nombre_cliente
