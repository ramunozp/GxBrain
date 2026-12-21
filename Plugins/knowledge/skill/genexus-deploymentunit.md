<!-- skill -->
# DeploymentUnit — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- Crear una DeploymentUnit / DPU
- Agrupar objetos para despliegue
- Asignar objetos a una unidad de deployment
- Configurar categoría de una DPU (frontend, backend, services)
- Listar objetos en una DeploymentUnit

## RAG de referencia
`knowledge/rag/genexus-deploymentunit-rag.md`

## Secuencia de herramientas

### Caso: Crear nueva DeploymentUnit
1. `check_object_exists` (objectName, objectType: "DeploymentUnit") — verificar que no exista DPU con ese nombre
2. `create_object` — `objectType: DeploymentUnit`, `objectName: <Nombre>`, `description` → si hay carpeta destino: `move_object_to_folder` (targetFolder)
3. `update_object_property` — `propertyName: Category`, `propertyValue: backend|frontend|services`
4. `update_object_property` (propertyName, propertyValue) — por cada objeto a asignar: agregar referencia al objeto

### Caso: Agregar objetos a DPU existente
1. `check_object_exists` — verificar que la DPU existe
2. `check_object_exists` — verificar que cada objeto a asignar existe en la KB
3. `update_object_property` (objectName, propertyName, propertyValue) — agregar cada objeto a la DPU

### Caso: Listar objetos de una DPU
1. `get_object_properties` — obtener propiedades y objetos asignados

## Restricciones críticas
- Un objeto solo puede pertenecer a una DeploymentUnit — verificar antes de asignar
- La categoría debe ser uno de: `frontend`, `backend`, `services`
- No crear DPU vacías — deben tener al menos un objeto al guardar
