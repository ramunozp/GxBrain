<!-- creado por RAMP -->
# Query RAG — GeneXus

## Definición
Objeto declarativo que define una consulta SELECT sobre la base de datos de la KB, orientado a reportes y análisis. No tiene SourcePart ni código ejecutable.

## Ejemplo
```genexus
Query VentasPorMes
  SELECT
      YEAR(VentaFecha)  as Anio,
      MONTH(VentaFecha) as Mes,
      SUM(VentaMonto)   as Total,
      COUNT(*)          as Cantidad
  FROM Venta
  WHERE VentaActivo = true
  GROUP BY YEAR(VentaFecha), MONTH(VentaFecha)
  ORDER BY Anio DESC, Mes DESC
```

## Reglas clave
- Usa atributos de la KB (no columnas físicas de SQL)
- `WHERE` recomendado para evitar consultas costosas sin filtro
- Alias descriptivos en campos calculados
- `GROUP BY` y `ORDER BY` opcionales
- No admite subconsultas complejas; para eso usar `DataProvider` + `For Each`

### JOIN
```
Query VentasConCliente
  SELECT
      ClienteNombre,
      VentaFecha,
      VentaMonto
  FROM Venta
  INNER JOIN Cliente ON Cliente.ClienteId = Venta.ClienteId
  WHERE VentaFecha >= Today() - 90
  ORDER BY VentaFecha DESC
```

Tipos: `INNER JOIN`, `LEFT JOIN`, `RIGHT JOIN`.

### HAVING (filtro post-agregación)
```
SELECT
    ClienteNombre,
    SUM(VentaMonto) as Total
FROM Venta
INNER JOIN Cliente ON Cliente.ClienteId = Venta.ClienteId
GROUP BY ClienteNombre
HAVING SUM(VentaMonto) >= 10000
ORDER BY Total DESC
```

### Parámetros
```
Query VentasPorCliente
  &pClienteId (Numeric)
  SELECT VentaFecha, VentaMonto
  FROM Venta
  WHERE ClienteId = &pClienteId
  ORDER BY VentaFecha DESC
```
Se invoca: `&resultado = VentasPorCliente(&pClienteId)`

### UNION / DISTINCT
- `UNION ALL` — une dos queries conservando duplicados
- `UNION` — une dos queries eliminando duplicados
- `SELECT DISTINCT` — elimina duplicados en el resultado

## Cuándo usar Query vs DataProvider
- **Query**: cuando se necesita SQL declarativo puro, sin lógica de negocio
- **DataProvider**: cuando se necesita lógica (If/Else, llamadas a Procedures, transformaciones)

