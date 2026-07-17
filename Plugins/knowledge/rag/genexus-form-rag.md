<!-- creado por RAMP -->
# Form RAG — GeneXus (Controles UI)

## Definición
Elementos visuales que componen la interfaz (Edit, Button, Grid, Combo, etc.).

## Ejemplo
```geneexus
Web Form
  Edit &nombre 'Nombre' size=40
  Button Guardar
  Grid v_grid, Source(&datos)
    Column &dato.Id header='ID'
```

## Reglas TDD clave
- Edit con variable vinculada
- Button con evento asignado
- Grid con columnas definidas
- Controles con etiqueta descriptiva
