<!-- skill -->
# SubTypeGroup — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- Crear un SubTypeGroup
- Especializar atributos mediante subtipos
- Definir herencia entre atributos en GeneXus
- Agregar atributo discriminante a una entidad
- Modelar variantes de un atributo base

## RAG de referencia
`knowledge/rag/genexus-subtypegroup-rag.md`

## Secuencia de herramientas

### Caso: Crear nuevo SubTypeGroup
1. `check_object_exists` — verificar que no exista SubTypeGroup con ese nombre
2. `check_object_exists` — verificar que el atributo base existe en la KB
3. `create_object` — `objectType: SubTypeGroup`, `objectName: <Nombre>`, `description: <descripción>` (carpeta: `move_object_to_folder` con `targetFolder`)
4. `update_object_property` — definir el atributo base
5. `update_object_property` — agregar cada subtipo con su nombre y valor
6. `update_object_property` — establecer atributo discriminante

### Caso: Agregar subtipos a SubTypeGroup existente
1. `check_object_exists` — verificar que el SubTypeGroup existe
2. `get_object_properties` — leer subtipos actuales para detectar duplicados
3. `update_object_property` — agregar cada nuevo subtipo

## Restricciones críticas
- Los subtipos deben tener nombres únicos dentro del SubTypeGroup
- El atributo base debe existir en la entidad antes de crear el SubTypeGroup
- Sin atributo discriminante no es posible identificar el subtipo activo en runtime
