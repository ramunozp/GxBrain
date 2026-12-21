<!-- creado por RAMP -->
# DataView RAG — GeneXus

## Definición
Un `DataView` mapea una **tabla externa** a atributos internos de la KB para que GeneXus navegue sobre ella. Se asocia a una tabla interna (propiedad `Associated table`) respaldada por una Transaction.

## Estructura
- Atributos: nombre interno de la KB + nombre físico externo (`ExternalName`) si difiere.
- Plataformas: una entrada por motor (SQLServer, Oracle, PostgreSQL, MySQL, SQLite, HANA, DB2, Informix, Access, DBF, Service…) con el nombre físico de la tabla/esquema.
- Índices: se mapean índice interno ↔ externo; el tipo es `Duplicate`, `Primary Key` o `Unique`.
- Con `Associated table` la composición puede quedar vacía (hereda estructura e índices).

## Navegación
- Con tabla asociada: `For Each` normal sobre la tabla asociada.
- Sin tabla asociada: `XFor Each <objeto> Index <índice>` … `XEndFor` (y `XFor First` … `When none` … `XEndFor` para un registro).
```
XFor Each CustomerExternal Index ICustomerExternal
    Where CustomerStatus = !'A'
    &Name = CustomerName
XEndFor
```

## Reglas
- Un DataView por tabla externa; mantener nombres externos en metadatos y nombres internos en el código.
- Los índices solo usan atributos ya definidos en el DataView.

## Fuente
Nexa `object-data-view.md`.
