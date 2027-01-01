<!-- skill -->
# SubTypeGroup — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- Crear un SubTypeGroup (grupo de subtipos)
- Agregar subtipos a un grupo existente
- Modelar el mismo concepto en distintos roles (Origen/Destino, Emisor/Receptor) sin duplicar datos

## RAG de referencia
`knowledge/rag/genexus-subtypegroup-rag.md`

## Tools
- `get_subtype_group(groupName)` — lee los subtipos de un grupo con su supertipo. Sin `groupName` lista los grupos de la KB.
- `create_subtype_group(groupName, description, subtypes)` — crea el grupo CON sus subtipos en una sola acción. `subtypes` = `'Subtipo:Supertipo, ...'`.
- `add_subtype(groupName, subtypeName, supertype)` — agrega un subtipo a un grupo existente.
- `create_object` NO crea SubType Groups (responde que uses `create_subtype_group`). `update_object_property` NO agrega subtipos.
- En el SDK el tipo del objeto es `Group`: úsalo como `objectType` en tools genéricas (`move_object_to_folder`, `delete_object`).

## Secuencia

### Caso: Crear nuevo SubTypeGroup
1. `get_subtype_group(groupName)` — confirmar que no existe.
2. Confirmar que cada supertipo existe como atributo (por ejemplo con `get_transaction_attributes` de su Transaction). Si falta, el plan puede crearlo antes con `add_transaction_attribute`.
3. `create_subtype_group` dentro del plan (`validate_plan` → aprobación → `apply_plan`).

Ejemplo: `groupName='Destino'`, `subtypes='DestinoPaisId:PaisId, DestinoPaisNombre:PaisNombre'`.

### Caso: Agregar subtipos a un grupo existente
1. `get_subtype_group(groupName)` — leer los subtipos actuales para no repetir nombres.
2. `add_subtype` por cada subtipo nuevo, dentro del plan.

## Restricciones críticas
- Cada subtipo es un atributo NUEVO: su nombre no puede existir ya en la KB.
- Cada subtipo deriva de un atributo o subtipo existente y hereda su tipo de dato.
- Nombres únicos; convención: prefijo de rol + nombre del supertipo.
- Si la creación falla, la tool borra lo que alcanzó a crear (grupo y atributos subtipo).
- Para usar el subtipo en una Transaction, la Transaction lo referencia como un atributo más por su nombre de subtipo; no le pongas propiedades propias (ver `genexus-subtypegroup-rag.md`, sección «Uso en una Transaction»).
