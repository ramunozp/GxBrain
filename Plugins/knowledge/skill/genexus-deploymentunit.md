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
1. `check_object_exists` — verificar que no exista DPU con ese nombre
2. `create_object` — `type: DeploymentUnit`, `name: <Nombre>`, `folder: <carpeta>`
3. `update_object_property` — `property: Category`, `value: backend|frontend|services`
4. `update_object_property` — por cada objeto a asignar: agregar referencia al objeto

### Caso: Agregar objetos a DPU existente
1. `check_object_exists` — verificar que la DPU existe
2. `check_object_exists` — verificar que cada objeto a asignar existe en la KB
3. `update_object_property` — agregar cada objeto a la DPU

### Caso: Listar objetos de una DPU
1. `get_object_properties` — obtener propiedades y objetos asignados

## Validación obligatoria
`knowledge/standards/deploymentunit_standard.md`

Antes de guardar, verificar:
- **R1 (ERROR)**: al menos un objeto asignado
- **R2 (ERROR)**: todos los objetos referenciados existen en la KB (`check_object_exists` para cada uno)
- **R3 (WARNING)**: categoría definida — si falta, asignar `backend` por defecto (C1)
- **R4 (WARNING)**: ningún objeto asignado a múltiples DPU

## Restricciones críticas
- Un objeto solo puede pertenecer a una DeploymentUnit — verificar antes de asignar
- La categoría debe ser uno de: `frontend`, `backend`, `services`
- No crear DPU vacías — deben tener al menos un objeto al guardar
