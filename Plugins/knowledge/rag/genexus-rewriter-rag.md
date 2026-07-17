<!-- creado por RAMP -->
# Rewriter RAG — GeneXus

## Definición
Reescribe URLs mediante reglas de transformación con regex.

## Ejemplo
```geneexus
Rewriter Tienda
  Rule 'Producto'
    Pattern = '/producto/(\d+)/(.*)'
    Replacement = '/ProductoDetalle.aspx?id=$1&slug=$2'
```

## Reglas TDD clave
- Al menos una regla definida
- Regex válida
- Reemplazo documentado
