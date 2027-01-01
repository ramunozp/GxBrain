<!-- skill -->
# SDT (Structured Data Type) — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un SDT para..."
- "agrega un tipo estructurado..."
- "necesito un DTO/estructura de datos..."
- "agrega items/miembros al SDT..."
- "el SDT necesita una colección de..."
- "modifica la estructura del SDT..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-sdt-rag.md`

## Secuencia de herramientas

### Caso: Crear SDT nuevo

1. `check_object_exists` (objectName, objectType: "SDT") → verificar que no exista
2. `create_object` (objectName, objectType: "SDT", description); si va en un módulo o carpeta, pásalo en el mismo `create_object` (`module` o `folder`)
3. `get_sdt_structure` → verificar estructura actual (debe estar vacía)
4. `add_sdt_item` (objectName, itemName, dataType, [length], description) → al menos un ítem obligatorio
5. Repetir `add_sdt_item` para cada miembro del SDT
6. Para items de tipo colección: `add_sdt_item` con isCollection=true
7. Para items basados en otro SDT (anidado): `add_sdt_item` con basedOnSdt="NombreSDT" en vez de dataType
   Ejemplo: `add_sdt_item(objectName: "MiSDT", itemName: "Direccion", basedOnSdt: "SdtDireccion", description: "Dirección")`
8. Para crear sub-niveles con sus propios items: usar `add_sdt_level` (crea el nivel contenedor) + `add_sdt_item` (agrega items dentro del nivel).
   `add_sdt_level(objectName, levelName, isCollection: true, collectionItemName: "Item")`

### Caso: Agregar items a SDT existente

1. `check_object_exists` → confirmar existencia
2. `get_sdt_items` → leer items actuales (para no duplicar)
3. Verificar que el item no exista ya
4. `add_sdt_item` (objectName, itemName, dataType | basedOnDomain | basedOnSdt, [length], [isCollection], description)

### Caso: Consultar estructura de SDT

1. `check_object_exists` → confirmar existencia
2. `get_sdt_structure` → estructura completa (incluye sub-niveles anidados vía `items`)
3. `get_sdt_items` → lista de items con tipos
4. Formatear la respuesta usando los datos reales de `get_sdt_structure`:
   - Items hoja: nombre, tipo y dominio (si aplica)
   - Niveles colección (isCollection=true): mostrar nombre + collectionItemName
   - Representar jerarquía con `<details open>` anidados y `<ul>`/`<li>`. Cada nivel de colección es un `<details>` con `<summary>` que muestra el nombre + tipo de colección
   - Items hoja van como `<li>` con formato `nombre: tipo (dominio Dominio) [Collection]`

   Formato de referencia:
   ```
   <details open><summary><b>SDT NombreSDT</b></summary><ul>
   <li>itemHoja: tipo (dominio Dominio)</li>
   <li><details open><summary>NivelColeccion [Collection of ItemName]</summary><ul>
   <li>subItem: tipo (dominio Dominio)</li>
   <li>otroSubItem: tipo</li>
   </ul></details></li>
   <li>otroItem: tipo [Collection]</li>
   </ul></details>
   ```

### Para agregar variables SDT en otros objetos
Cuando un Procedure/WebPanel/Transaction necesita usar este SDT como variable:
```text
add_sdt_variable(
  objectName: "[nombre del objeto]",
  variableName: "[nombre]",
  sdtName: "[NombreSDT]",
  sdtModule: "[modulo]",
  isCollection: false/true,
  description: "[descripción]"
)
```
NUNCA usar `add_variable` para variables de tipo SDT — siempre `add_sdt_variable`.

## Restricciones
- Cada ítem necesita tipo: exactamente uno de `dataType` (primitivo), `basedOnDomain` o `basedOnSdt`.
- Las tools de SDT no tienen parámetro de valor por defecto para los ítems: no lo prometas al usuario.
- `add_sdt_level` acepta `parentLevelName` para anidar el sub-nivel dentro de otro; si se omite, va en la raíz.
