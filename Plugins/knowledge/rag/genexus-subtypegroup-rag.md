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

## Fuente
Nexa `object-subtype-group.md`. Las reglas "subtipos exclusivos" y "atributo discriminante" de versiones anteriores no tenían fuente y se eliminaron.
