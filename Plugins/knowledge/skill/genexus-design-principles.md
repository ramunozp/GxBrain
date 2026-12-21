<!-- skill -->
# Principios de Diseño GeneXus — Skill de Consulta

## Triggers
Activar cuando el usuario pide:
- "cómo debería diseñar [interfaz]"
- "qué principios de UI aplicar en [WebPanel]"
- "buenas prácticas de layout para [pantalla]"
- "el botón es accesible?"
- "contraste correcto en [pantalla]?"
- "qué tokens usar para [elemento]?"
- "mejores prácticas de arquitectura visual para..."

## RAG de referencia
Contenido autocontenido en este skill (no existe RAG propio): consultar los principios y tablas de abajo.

## Descripción
Skill de consulta. Guía el razonamiento del agente antes de crear o modificar WebPanels, Panels y layouts. No ejecuta tools de modificación directamente.

## Secuencia de herramientas

### Caso: Evaluar diseño de un objeto existente
1. `check_object_exists` (objectName, objectType) → confirmar existencia
2. `get_object_context` (objectName) → revisar estructura general
3. Aplicar checklist de principios y reportar hallazgos al usuario

### Caso: Orientar diseño antes de crear un objeto
No requiere tools — aplicar principios directamente al generar el código del nuevo objeto.

## Principios clave a aplicar

| Principio | Aplicación concreta |
|-----------|---------------------|
| Ley de Fitts | Botones CTA altura >= 48px en móvil (padding 16px con font 16px) |
| Escala tipográfica | Solo tokens `$fontSizes.*` — prohibido font-size arbitrario |
| Contraste WCAG AA | text-primary (#212529) sobre surface (#ffffff) = 16:1 |
| Spacing system | Solo tokens `$spacing` (4, 8, 12, 16, 24, 32, 48) — nunca px arbitrarios |
| Grayscale first | Layout debe funcionar sin color antes de aplicar tokens de marca |
| Máx 3 elementos visuales | Cada sección con máximo 3 tipos de control distintos |
| Fewer borders | Usar `class="surface"` con box-shadow en lugar de bordes directos |

## Tabla de contraste WCAG verificado

| Texto | Fondo | Ratio | Estado |
|-------|-------|-------|--------|
| text-primary (#212529) | surface (#ffffff) | 16:1 | ✅ AA |
| text-secondary (#6c757d) | surface (#ffffff) | 5.2:1 | ✅ AA |
| btn-primary text (#fff) | brand-primary (#1c6ef2) | 4.54:1 | ✅ AA |
| brand-primary (#5a9cf8) | page-bg dark (#10151d) | 4.8:1 | ✅ AA dark |

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | En dark mode usar brand-primary (#5a9cf8), NO (#1c6ef2) — ratio insuficiente (3.7:1) |
| R2 | Prohibido font-size arbitrario — siempre usar tokens DSO |
| R3 | Solo tokens $spacing para padding y gap — nunca px arbitrarios |
| R4 | Aplicar estos principios ANTES de generar código de un nuevo Panel o WebPanel |
