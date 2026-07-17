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
2. `create_object` (name, type=Menu, folder)
3. `get_object_properties` — revisar propiedades del menú creado
4. `update_object_property` — configurar propiedades generales si aplica

### Caso: Verificar objetos destino antes de agregar opciones
1. `check_object_exists` — verificar que cada objeto destino de los links exista en la KB
   (repetir por cada opción que se vaya a agregar)

### Caso: Configurar propiedad de un Menu existente
1. `check_object_exists`
2. `get_object_properties`
3. `update_object_property`

## Nota sobre partes del Menu
El objeto Menu **no tiene EventsPart ni RulesPart modificables vía MCP**. Su estructura de opciones y jerarquía se define en el diseño visual del objeto en el IDE de GeneXus. Las herramientas MCP disponibles son `get_object_properties` y `update_object_property`.

## Validación obligatoria
`knowledge/standards/menu_standard.md`

## Restricciones críticas
- R1: Cada opción debe tener link a objeto válido de la KB — verificar con `check_object_exists` antes de definirla
- R2: Opciones con datos sensibles deben tener `SecurityLevel` o `SecurityPermission`
- R3: Sin rutas duplicadas entre opciones — revisar antes de agregar
- R4: Nombres descriptivos en idioma de la KB — no usar "Opcion1", "Item2"
