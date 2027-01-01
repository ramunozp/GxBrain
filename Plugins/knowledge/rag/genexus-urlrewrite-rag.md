<!-- creado por RAMP -->
# URLRewrite RAG — GeneXus

## Definición
Objeto que define mapeos de URLs amigables a objetos web invocables de la KB (por ejemplo, WebPanel). Permite SEO-friendly URLs y rutas limpias sin exponer nombres de objetos internos.

## Sintaxis
Objeto `URLRewrite` con reglas `<fuente> => <destino>;` (referencia oficial de GeneXus 18; la herramienta `add_urlrewrite_rule` usa el mismo formato):
```genexus
URLRewrite ClientesWeb
{
    clientes/{&ClienteId} => ClienteDetalle(&ClienteId);
    home => Home;
}
```
Las variables de los marcadores `{&Var}` se declaran en la región de variables con `DataType` obligatorio.

Restricciones de la referencia: el destino nunca es un objeto `API`; el destino debe tener `Encrypt URL parameters = No` y el entorno `Parameters Style = Named`.

## Reglas clave
- El patrón de URL debe ser único (no puede haber dos reglas con el mismo patrón)
- El objeto destino debe existir en la KB
- Los parámetros en el patrón `{id}` se mapean a variables del objeto destino
- Las reglas se evalúan en orden; las más específicas deben ir primero

## Rewriter
`Rewriter` es un alias de `URLRewrite` en este conocimiento: no hay un tipo de objeto aparte ni reglas con regex en la referencia oficial. No se verificó un tipo Rewriter con expresiones regulares.

## Validaciones
- Patrón definido y no vacío (la regla usa `=>`)
- Objeto destino existente en KB
- Sin conflicto con otros patrones del mismo objeto URLRewrite

