<!-- creado por RAMP -->
# Rewriter RAG — GeneXus

## Definición
El objeto `URL Rewrite` (alias Rewriter) asocia URLs amigables a invocaciones de objetos web. Las reglas son `<fuente> => <destino>;` (no usan regex con `Pattern/Replacement`).

## Ejemplo
```text
home => Home;
about => About;
customers/{&CustomerId} => ViewCustomer(&CustomerId);
```
Las variables de los marcadores `{&Var}` se declaran en la región de variables con `DataType` obligatorio (p. ej. `CustomerId [ DataType = 'Attribute:CustomerId' ]`).

## Reglas
- Cada regla termina en `;` y usa `=>`.
- El destino debe existir y ser invocable desde web; nunca un objeto `API`.
- No repetir patrones fuente dentro del objeto ni solaparlos entre objetos `URLRewrite`.
- Requisitos: objetos destino con `Encrypt URL parameters = No`, entorno con `Parameters Style = Named`, y objetos web afectados con `Web User Experience = Smooth`.
- Con algún `URLRewrite` presente, `Link()` devuelve rutas relativas al servidor (`/ruta`).
- Herramienta: `add_urlrewrite_rule`. Detalle adicional en `genexus-urlrewrite-rag.md`.

## Fuente
Fuente: documentación oficial de GeneXus.
