<!-- skill -->
# URLRewrite — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- Crear un URLRewrite
- Mapear una URL amigable a un objeto web de GeneXus
- Configurar rutas limpias (SEO-friendly) sin regex compleja
- Asociar parámetros de URL a variables de un WebPanel o Procedure REST
- Definir rutas de la aplicación web

## RAG de referencia
`knowledge/rag/genexus-urlrewrite-rag.md`

## Secuencia de herramientas

### Caso: Crear nuevo URLRewrite
1. `check_object_exists` — verificar que no exista URLRewrite con ese nombre
2. `check_object_exists` — verificar que el objeto destino (WebPanel u otro objeto web) existe en la KB y no es un API
3. `create_object` — `objectType: URLRewrite`, `objectName: <Nombre>`, `description: <descripción>`; si va en un módulo o carpeta, pásalo en el mismo `create_object` (`module` o `folder`)
4. `add_urlrewrite_rule` (objectName, friendlyName, targetObject) — una llamada por regla; genera `<friendlyName> => <targetObject>;`

### Caso: Agregar regla a URLRewrite existente
1. `check_object_exists` — verificar que el URLRewrite existe
2. Ninguna tool lee las reglas actuales: pide al usuario que las copie para detectar conflictos
3. `add_urlrewrite_rule` (objectName, friendlyName, targetObject) — agregar la regla

## Restricciones críticas
- El patrón debe ser único dentro del URLRewrite — no puede haber dos reglas con el mismo patrón
- Las reglas se evalúan en orden; definir las más específicas primero
- `Rewriter` es alias de URLRewrite en este conocimiento; no hay reglas con regex verificadas
- El objeto destino debe estar publicado y accesible en la KB
