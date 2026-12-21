<!-- skill -->
# Image — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "agrega una imagen..."
- "crea el recurso de imagen..."
- "registra el ícono/logo..."
- "quiero usar una imagen en..."
- "agrega variante de imagen para..."

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-image-rag.md`

## Secuencia de herramientas

### Caso: Crear Image nuevo
1. `check_object_exists` (objectName, objectType: "Image") → si existe, pasar al caso Modificar
2. `create_object` (objectName, objectType: "Image", description); si debe ir en una carpeta/módulo: `move_object_to_folder` (objectName, objectType: "Image", targetFolder)
3. `update_object_property` (objectName, objectType: "Image", propertyName: DefaultImage o variante por defecto, propertyValue: ruta del archivo)
4. Si hay variantes adicionales por estilo: `update_object_property` por cada variante (objectName, propertyName: variante/estilo, propertyValue: ruta)

### Caso: Modificar Image existente (agregar variante)
1. `check_object_exists` (objectName, objectType: "Image") → confirmar existencia
2. `get_object_properties` → leer variantes actuales
3. `update_object_property` (agregar o actualizar la variante correspondiente)

### Caso: Mover Image a carpeta
1. `check_object_exists` (objectName, objectType: "Image")
2. `move_object_to_folder` (objectName, objectType: "Image", targetFolder)

## Restricciones críticas
- Debe tener al menos una variante — sin variantes el objeto no tiene contenido visual (R1)
- Formatos válidos: jpg, png, svg — otros formatos no se renderizan (R2)
- Siempre crear variante por defecto — necesaria cuando no hay variante específica para el contexto (R3)
- Resolución adecuada para no afectar performance (R4)
