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
2. `create_object` (name, type: "SDT", [folder])
3. `get_sdt_structure` → verificar estructura actual (debe estar vacía)
4. `add_sdt_item` (objectName, itemName, dataType, [length]) → al menos un ítem obligatorio
5. Repetir `add_sdt_item` para cada miembro del SDT
6. Para items de tipo colección: `add_sdt_item` con isCollection=true
7. Para items basados en otro SDT (anidado): `add_sdt_item` con basedOnSdt="NombreSDT" en vez de dataType
   Ejemplo: `add_sdt_item(objectName: "MiSDT", itemName: "Direccion", basedOnSdt: "SdtDireccion")`
8. Para crear sub-niveles con sus propios items: usar `add_sdt_level` (crea el nivel contenedor) + `add_sdt_item` (agrega items dentro del nivel).
   `add_sdt_level(objectName, levelName, isCollection: true, collectionItemName: "Item")`

### Caso: Agregar items a SDT existente

1. `check_object_exists` → confirmar existencia
2. `get_sdt_items` → leer items actuales (para no duplicar)
3. Verificar que el item no exista ya
4. `add_sdt_item` (objectName, itemName, dataType | basedOnDomain | basedOnSdt, [length], [isCollection])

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

## Validación obligatoria
Aplicar `knowledge/standards/sdt_standard.md`:
- **Fase Red** antes de escribir código (reglas R1-R7)
- **Fase Green** si GeneXus rechaza el Save() (correcciones C1-C3)

## Restricciones críticas (del standard)

| Regla | Descripción |
|-------|-------------|
| R2 | Un SDT DEBE tener al menos un ítem — SDT sin miembros no tiene utilidad funcional |
| R3 | Tipos de datos SIEMPRE explícitos — nunca implícitos |
| R4 | Nombres de items en PascalCase sin prefijos (`NombreCliente`, no `&nombreCliente`) |
| R7 | Items de tipo `Collection` DEBEN tener SDT hijo definido — sin tipo no puede serializarse |
| SDK | Un SDT NO puede guardarse sin al menos un ítem — SDK rechaza `Save()` si `SDTStructure` está vacío |

### Tipos de datos válidos para items SDT
- `VarChar(n)` — cadena variable
- `Numeric(n.d)` — numérico con decimales
- `Date` — fecha
- `DateTime` — fecha y hora
- `Boolean` — booleano
- `Image` — imagen
- `Nombre de otro SDT` (vía `basedOnSdt`) — para items anidados

### Para agregar variables SDT en otros objetos
Cuando un Procedure/WebPanel/Transaction necesita usar este SDT como variable:
```
add_sdt_variable(
  objectName: "[nombre del objeto]",
  variableName: "[nombre]",
  sdtName: "[NombreSDT]",
  sdtModule: "[modulo]",
  isCollection: false/true
)
```
NUNCA usar `add_variable` para variables de tipo SDT — siempre `add_sdt_variable`.
