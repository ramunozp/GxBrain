<!-- creado por RAMP -->
# SubTypeGroup RAG — GeneXus

## Definición
Un `SubType Group` es un contenedor lógico de **subtipos**: alias de un atributo (o de otro subtipo) con un nombre que expresa un rol, sin duplicar datos. No es una tabla física.

## Usos
- Mismo concepto en distintos roles: `DepartureAirportId` / `ArrivalAirportId` sobre `AirportId`.
- Relaciones recursivas: `ManagerId` sobre `EmployeeId`.
- Herencia lógica: `StudentId` sobre `PersonId`.
- Permite que una Transaction (p. ej. `Flight`) referencie dos veces la misma entidad sin propiedades extra.

## Reglas
- Cada subtipo tiene nombre único y deriva de un atributo o subtipo existente (`<subtipo> : <base>`).
- Pueden sobrescribirse propiedades del supertipo (por ejemplo `Description`).
- Convención: nombre del subtipo = prefijo de rol + nombre base.

## Uso en una Transaction
- Una Transaction referencia el subtipo como cualquier otro atributo: así puede tener dos referencias a la misma entidad (por ejemplo, `DepartureAirportId` y `ArrivalAirportId` sobre `AirportId`).
- Un subtipo hereda el tipo de dato de su atributo base y puede sobrescribir propiedades como `Description`.
- No agregues propiedades propias en una FK, un atributo extendido o un subtipo dentro de la Transaction.
- Los subtipos de un mismo grupo quedan asociados: desde un subtipo de referencia, GeneXus infiere sus atributos vinculados (ver `genexus-modelado-datos-rag.md`).

## Fuente
Documentación oficial de GeneXus, objeto SubType Group.
