<!-- creado por RAMP -->
# DataView RAG — GeneXus

## Definición
Un `DataView` mapea una **tabla externa** a atributos internos de la KB para que GeneXus navegue sobre ella. Se asocia a una tabla interna (propiedad `Associated table`) respaldada por una Transaction.

## Estructura
- Atributos: nombre interno de la KB + nombre físico externo (`ExternalName`) si difiere.
- Plataformas: una entrada por motor con el nombre físico de la tabla y el esquema. Valores admitidos: `Access`, `AS400`, `DB2Common`, `DB2400`, `DBFCDX`, `DBFIDX`, `Informix`, `Oracle`, `SQLServer`, `SQLCE`, `PostgreSQL`, `MySQL`, `SQLite`, `Service`, `HANA`, `Dameng`.
- Índices: se mapean índice interno ↔ externo; el tipo es `Duplicate` (por defecto), `Primary Key` o `Unique`.
- Con `Associated table` la composición puede quedar vacía (hereda estructura e índices).

## Navegación
Con tabla asociada se usa `For Each` normal sobre la tabla asociada:
```
For Each CustomerExternal
    Order CustomerName
    Where CustomerStatus = !'A'
    &Name = CustomerName
EndFor
```
La referencia también muestra navegación por índice sin tabla asociada (`For Each … Index`), pero la marca como no válida: usar tabla asociada.

## Reglas
- Un DataView por tabla externa; mantener nombres externos en metadatos y nombres internos en el código.
- Los índices solo usan atributos ya definidos en el DataView.
- Solo crear índices de usuario (prefijo `U`) si hay justificación; nunca crear ni modificar los automáticos (prefijo `I`).

## Fuente
Referencia de GeneXus 18, objeto DataView.
