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
2. Crear el Deployment Unit en el IDE de GeneXus: `create_object` no soporta este tipo (no verificado vía MCP). Si ya existe, verificarlo con `check_object_exists`.
3. La categoría del Deployment Unit (`Frontend`, `BackendServices`, …) no está verificada vía MCP: confírmala en la KB antes de cambiarla.
4. No hay una tool verificada para asignar objetos a la DPU: pide al usuario que lo haga en el IDE de GeneXus

### Caso: Agregar objetos a DPU existente
1. `check_object_exists` — verificar que la DPU existe
2. `check_object_exists` — verificar que cada objeto a asignar existe en la KB
3. No hay una tool verificada para agregar objetos a la DPU: el usuario los agrega en el IDE de GeneXus

### Caso: Listar objetos de una DPU
1. `get_object_properties` — obtener propiedades y objetos asignados

## Restricciones críticas
- Un objeto solo puede pertenecer a una DeploymentUnit — verificar antes de asignar
- La categoría debe ser uno de: `frontend`, `backend`, `services`
- No crear DPU vacías — deben tener al menos un objeto al guardar
