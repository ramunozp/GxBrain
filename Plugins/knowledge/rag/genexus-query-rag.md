<!-- creado por RAMP -->
# Query RAG — GeneXus

## Definición
Objeto declarativo que define una consulta sobre atributos de las transacciones de la KB, orientado a reportes y análisis. Su definición no es SQL: tiene expresiones, `#Parameters`, `#Filters`, `#Orders` y `#Properties`. No tiene SourcePart.

## Ejemplo
```
Query VentasPorMes
{
    Element1 = Month(VentaFecha) [ Description = 'Mes' ]
    Element2 = Sum(VentaMonto) [ Description = 'Total' ]

    #Parameters
        FromDate [ DataType = 'Date' ]
        ToDate [ DataType = 'Date' ]
    #End

    #Filters
        VentaFecha >= &FromDate;
        VentaFecha <= &ToDate;
    #End

    #Orders
        Month(VentaFecha)
    #End

    #Properties
        Title = "Ventas por mes"
        OutputType = "Pivot Table"
    #End
}
```

## Reglas clave
- Los atributos usados deben estar definidos en Transactions de la KB.
- Cada expresión va en una línea: `alias = expresión [ Description = '...' ]`.
- Los filtros de `#Filters` se combinan con AND; cada uno termina en `;`.
- Las agregaciones admitidas son `Count`, `Sum`, `Average`, `Min`, `Max`.
- Cláusulas admitidas dentro de una expresión: `BY`, `DEFINED BY`, `WEIGHTED BY`, `FOR EACH`, `WHERE`.
- `Exists` no se usa en ninguna expresión ni cláusula.

### Agrupar
Las agregaciones con `BY` agrupan el resultado por atributos:
```
Query VentasPorCategoria
{
    Element1 = Sum(VentaMonto) BY CategoriaNombre [ Description = 'Total por categoría' ]

    #Parameters
    #End

    #Filters
    #End

    #Orders
    #End

    #Properties
        OutputType = "Chart"
    #End
}
```

### Parámetros
Se declaran en `#Parameters` sin prefijo y se usan con `&` en `#Filters`:
```
#Parameters
    FromDate [ DataType = 'Date' ]
#End
#Filters
    VentaFecha >= &FromDate;
#End
```

### Uniones entre transacciones
La referencia indica definir la ruta de unión en la sección de expresiones. No hay sintaxis de `JOIN` SQL en este objeto.

## Cuándo usar Query vs DataProvider
- **Query**: cuando se necesita SQL declarativo puro, sin lógica de negocio
- **DataProvider**: cuando se necesita lógica (If/Else, llamadas a Procedures, transformaciones)

## Fuente
Referencia de GeneXus 18, objeto Query.

