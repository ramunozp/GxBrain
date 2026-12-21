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
2. `check_object_exists` — verificar que el objeto destino (WebPanel, Procedure) existe en la KB
3. `create_object` — `objectType: URLRewrite`, `objectName: <Nombre>`, `description: <descripción>` (carpeta: `move_object_to_folder` con `targetFolder`)
4. `update_object_property` (propertyName: `Pattern`, propertyValue) — definir el patrón de URL
5. `update_object_property` (propertyName: `Destination`, propertyValue) — definir el objeto destino
6. `update_object_property` — mapear parámetros del patrón a variables del objeto destino

### Caso: Agregar regla a URLRewrite existente
1. `check_object_exists` — verificar que el URLRewrite existe
2. `get_object_properties` — leer patrones actuales para detectar conflictos
3. `update_object_property` — agregar nueva regla de mapeo

## Restricciones críticas
- El patrón debe ser único dentro del URLRewrite — no puede haber dos reglas con el mismo patrón
- Las reglas se evalúan en orden; definir las más específicas primero
- Diferencia con Rewriter: URLRewrite es mapeo simple path→objeto; Rewriter usa regex compleja
- El objeto destino debe estar publicado y accesible en la KB
