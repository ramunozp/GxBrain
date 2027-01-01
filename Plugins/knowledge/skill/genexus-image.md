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
2. `create_object` (objectName, objectType: "Image", description); si va en un módulo o carpeta, pásalo en el mismo `create_object` (`module` o `folder`). `create_object` genera solo una imagen de placeholder de 16×16 píxeles: no carga el archivo real.
3. Cargar el archivo real y sus variantes: no hay una tool verificada para subir archivos de imagen. Indica al usuario que lo haga en el IDE de GeneXus o pide confirmación antes de intentar `update_object_property`.

### Caso: Modificar Image existente (agregar variante)
1. `check_object_exists` (objectName, objectType: "Image") → confirmar existencia
2. `get_object_properties` → leer variantes actuales
3. `update_object_property` (agregar o actualizar la variante correspondiente)

### Caso: Mover Image a carpeta
1. `check_object_exists` (objectName, objectType: "Image")
2. `move_object_to_folder` (objectName, objectType: "Image", targetFolder)

## Restricciones críticas
- Debe tener al menos una variante — sin variantes el objeto no tiene contenido visual (R1)
- Formatos: png, jpeg, bmp y gif en todas las plataformas; svg solo en web (R2). Para svg no definas variantes de densidad ni de estilo.
- Crear una variante por defecto (sin densidad, idioma ni estilo específicos), para cuando no haya una variante exacta para el contexto (R3)
- Usa una resolución adecuada para no afectar el rendimiento (R4)
