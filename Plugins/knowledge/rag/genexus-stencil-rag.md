<!-- creado por RAMP -->
# Stencil RAG — GeneXus

## Definición
Control visual reutilizable con diseño responsivo y propiedades expuestas.

## Ejemplo
```geneexus
Stencil DateRangeSelector
  Parm in:pFechaMin (Date)
  Parm out:oFechaDesde (Date)
  Parm out:oFechaHasta (Date)
  Properties
    ColorBorde (Character(20)) = '#CCC'
  Events
    Start
      &oFechaDesde = &pFechaMin
      &oFechaHasta = today()
```

## Reglas TDD clave
- Interfaz visual definida
- Diseño responsivo (media queries)
- Propiedades con tipo explícito
- Encapsulamiento
