<!-- skill -->
# Menu — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "crea un menú", "nuevo Menu de navegación"
- "agrega opción al menú", "agrega submenú"
- "modifica el Menu X", "agrega seguridad a opción de menú"
- "menú con permisos por rol", "menú principal de la aplicación"

## RAG de referencia
`knowledge/rag/genexus-menu-rag.md`

## Secuencia de herramientas

### Caso: Crear Menu nuevo
1. `check_object_exists` — verificar que no exista
2. `create_object` (objectName, objectType=Menu, description); si debe ir en una carpeta/módulo: `move_object_to_folder` (objectName, objectType=Menu, targetFolder)
3. `get_object_properties` — revisar propiedades del menú creado
4. `update_object_property` (objectName, objectType=Menu, propertyName, propertyValue) — configurar propiedades generales si aplica

### Caso: Verificar objetos destino antes de agregar opciones
1. `check_object_exists` — verificar que cada objeto destino de los links exista en la KB
   (repetir por cada opción que se vaya a agregar)

### Caso: Configurar propiedad de un Menu existente
1. `check_object_exists`
2. `get_object_properties`
3. `update_object_property` (objectName, objectType=Menu, propertyName, propertyValue)

## Nota sobre partes del Menu
El objeto Menu **no tiene EventsPart ni RulesPart modificables vía MCP** (no tiene parts). Las opciones se agregan con `add_menu_option` (objectName, description, targetObject, targetType, callType); las propiedades generales con `get_object_properties` y `update_object_property`. La jerarquía/submenús se ajustan en el diseño visual del objeto en el IDE de GeneXus.

### Caso: Agregar opción a un Menu
1. `check_object_exists` (objectName: objeto destino) → verificar que exista
2. `add_menu_option` (objectName: nombre del Menu, description: texto de la opción, targetObject, targetType, callType)

## Restricciones críticas
- R1: Cada opción debe tener link a objeto válido de la KB — verificar con `check_object_exists` antes de definirla
- R2: Opciones con datos sensibles deben tener `SecurityLevel` o `SecurityPermission`
- R3: Sin rutas duplicadas entre opciones — revisar antes de agregar
- R4: Nombres descriptivos en idioma de la KB — no usar "Opcion1", "Item2"
