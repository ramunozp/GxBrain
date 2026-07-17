<!-- creado por RAMP -->
# Formula RAG — GeneXus

## Definición
Funciones de agregación: Sum, Count, Avg, Max, Min.

## Ejemplo
```geneexus
&total = Sum(Venta.Monto, Venta.Activo = true)
&count = Count(Cliente, Cliente.Pais = 'Chile')
&promedio = Avg(Producto.Precio)

// Con Group
return Producto group Producto.Categoria
{
    Total = Sum(DetalleVenta.Subtotal)
}
```

## Reglas TDD clave
- Sum requiere campo numérico
- Group con función de agregación
- Máximo 1 nivel de anidación
- Filtro implícito por PK: usar Unique para romperlo
