<!-- creado por RAMP -->
# UserControl RAG — GeneXus

## Definición
Control personalizado con archivo .control, scripts JS y propiedades expuestas.

## Ejemplo .control
```xml
<UserControl id="MiControl" name="Selector">
  <Properties>
    <Property name="ValorMin" type="Numeric" default="0" />
    <Property name="ColorActivo" type="Character" default="#06C" />
  </Properties>
  <Scripts>
    <Script src="control.js" />
  </Scripts>
</UserControl>
```

## Reglas TDD clave
- Archivo .control existente
- Propiedades con nombre y tipo
- Scripts JS standalone
- Scripts correctamente referenciados
