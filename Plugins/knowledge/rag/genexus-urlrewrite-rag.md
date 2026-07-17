<!-- creado por RAMP -->
# URLRewrite RAG — GeneXus

## Definición
Objeto que define mapeos de URLs amigables a objetos web de la KB (WebPanel, Procedure REST). Permite SEO-friendly URLs y rutas limpias sin exponer nombres de objetos internos.

## Sintaxis
```genexus
URLRewrite ClienteDetalle
    URL Pattern: "/clientes/{id}"
    Maps to: WebPanelClienteDetalle
    Parameters: &ClienteId = {id}
```

## Reglas clave
- El patrón de URL debe ser único (no puede haber dos reglas con el mismo patrón)
- El objeto destino debe existir en la KB
- Los parámetros en el patrón `{id}` se mapean a variables del objeto destino
- Las reglas se evalúan en orden; las más específicas deben ir primero

## Diferencia con Rewriter
- **URLRewrite**: mapeo simple path → objeto, sin regex compleja
- **Rewriter**: transformación avanzada de URL con expresiones regulares (renombrar, redireccionar)

## Validaciones
- Patrón definido y no vacío
- Objeto destino existente en KB
- Sin conflicto con otros patrones del mismo objeto URLRewrite

## Referencias
- Standard: `knowledge/standards/urlrewrite_standard.md`
