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

## Cuándo usar Query vs DataProvider
- **Query**: cuando se necesita SQL declarativo puro, sin lógica de negocio
- **DataProvider**: cuando se necesita lógica (If/Else, llamadas a Procedures, transformaciones)

## Referencias
- Standard: `knowledge/standards/query_standard.md`
