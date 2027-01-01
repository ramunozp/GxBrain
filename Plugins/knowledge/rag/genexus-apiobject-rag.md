<!-- creado por RAMP -->
# API Object RAG — GeneXus

## Definición
El objeto `API` define servicios que **delegan** la implementación en objetos invocables (Procedure, Data Provider…). No es un Procedure con anotaciones REST. Se prefiere REST (`RESTProtocol = true`); gRPC solo si se pide explícitamente.

## Servicio
```
[Description("Obtiene un cliente")]
[RestMethod(GET)]
[RestPath('/customers/{&CustomerId}')]
GetCustomer(in: &CustomerId, out: &CustomerInfo)
    => GetCustomer(&CustomerId, &CustomerInfo);
```
- Una llamada de implementación por servicio, con todos los argumentos explícitos; las salidas se enlazan por referencia (`out`).
- Anotaciones antes de la declaración: `[RestMethod(GET|POST|PUT|DELETE)]` (por defecto GET), `[RestPath('...')]` (por defecto el nombre del servicio, con `{&var}`), `[Header('Nombre', &var)]`, `[Description("...")]` (obligatoria si el objeto está incluido en un MCP Server), `[SecurityLevel(None|Authentication|Authorization)]` (por defecto `None`), `[SecurityPermission("permiso")]`.

## Eventos
`Before`, `<servicio>.Before`, `<servicio>.After`, `After`, ejecutados en ese orden alrededor de la llamada. Solo orquestación: **sin** acceso directo a BD (`For Each`, `New`, `Delete`, `Commit`, `Rollback`).

## Reglas
- La firma de la llamada debe coincidir con la regla `Parm` del objeto implementador.
- Usar API Object **o** definición Web Service en el objeto destino, nunca ambos.
- Declarar variables estándar según contexto (`RestMethod`, `RestCode`, etc.) con `DataType` explícito.

## Fuente
Fuente: documentación oficial de GeneXus. Ver también `genexus-security-rag.md`.
