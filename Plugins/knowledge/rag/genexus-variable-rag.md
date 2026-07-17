<!-- creado por RAMP -->
# Variable RAG — GeneXus

## Definición
Valor temporal en memoria dentro de un objeto. NO persiste en base de datos. Se declara con prefijo `&`.

## Sintaxis de declaración
```geneexus
&nombre (Tipo)[(longitud, decimales)]
```

## Tipos primitivos
| Tipo | Ejemplo |
|------|---------|
| `Character(n)` | `&nombre (Character(100))` |
| `Numeric(n,d)` | `&total (Numeric)(12,2)` |
| `Boolean` | `&activo (Boolean)` |
| `Date` | `&fecha (Date)` |
| `DateTime` | `&fechaHora (DateTime)` |
| `GUID` | `&id (GUID)` |

## Tipos nativos GeneXus (GeneXus.Common)
| Variable | SDT | Módulo | isCollection |
|----------|-----|--------|--------------|
| `&Message` | `Messages.Message` | `GeneXus.Common` | false |
| `&Messages` | `Messages` | `GeneXus.Common` | true |

## Patrón Messages (orden obligatorio)
```geneexus
&Message = new()
&Message.Id = !"MSG-001"
&Message.Type = MessageTypes.Error
&Message.Description = "Descripción del error"
&Messages.Add(&Message)
```
Orden fijo: `new()` → `Id` → `Type` → `Description` → `Add()`. El `Add()` va ÚLTIMO.

## Tipos GAM
```geneexus
&GAMError   (GeneXus.SD.AccessManager.Error)
&GAMSession (GeneXus.SD.AccessManager.Session)
&GAMUser    (GeneXus.SD.AccessManager.User)
```

## Variables estándar por contexto

### Todos los objetos
- `&Pgmname (Character(128))` — nombre activo del programa
- `&Pgmdesc (Character(256))` — descripción activa del programa

### Runtime (opcionales)
- `&Today (Date)` — fecha actual
- `&Time (Character(8))` — hora al iniciar

### Transaction
- `&Mode (Character(3))` — `TrnMode.Insert` / `TrnMode.Update` / `TrnMode.Delete` / `TrnMode.Display`

### API (objetos REST)
- `&RestMethod (HttpMethod, GeneXus)` — método HTTP
- `&RestCode (Numeric(3.0))` — HTTP status code

### Error_Handler
Cuando la regla `Error_Handler` está definida:
- `&Err (Numeric(3.0))`, `&ErrMsg (Character(255))`, `&GxDBErr (Numeric(5.0))`, `&GxDBTxt (Character(255))`
- `&GxDbSqlState (Character(5))`, `&GxOper (Character(30))`, `&GxErrTbl (Character(30))`, `&GxErrOpt (Numeric(1.0))`

## Colecciones
```geneexus
&resultados (Collection of ClienteDto)
&dto (ClienteDto)
```

## Limitaciones SDK GeneXus 18 Build 18.15.13 (U14)
- Propiedad `BasedOn` NO disponible — no intentar crear variables con BasedOn apuntando a un Domain
- Si se necesita una variable basada en dominio: usar el tipo base del dominio directamente

## Errores comunes
- Usar `add_variable` para `&Message` o `&Messages` → deben usarse con `add_sdt_variable`
- Declarar `&Message` sin `&Messages` → no se puede usar `.Add()`
- Omitir `&Message = new()` antes de `&Messages.Add(&Message)` → error en runtime
- Nombres en minúsculas o con underscore → usar PascalCase: `&NombreCliente` no `&nombre_cliente`
