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
| Escala tipográfica | Solo tokens `$fontSizes.*` del DSO — evitar font-size arbitrario |
| Contraste WCAG AA | Texto normal: mínimo 4.5:1 (ver tabla). Ejemplo: #212529 sobre #ffffff = 15.4:1 |
| Spacing system | Usar la escala de `$spacing` del DSO (p. ej. 4, 8, 12, 16, 24, 32, 48) — evitar px arbitrarios |
| Grayscale first | Layout debe funcionar sin color antes de aplicar tokens de marca |
| Máx 3 elementos visuales | Cada sección con máximo 3 tipos de control distintos |
| Fewer borders | Usar `class="surface"` con box-shadow en lugar de bordes directos |

## Contraste WCAG de los colores de ejemplo

Cálculo de luminancia relativa (WCAG 2). Son colores de ejemplo, no tokens del DSO: los tokens reales se leen con `dump_dso`.

| Texto | Fondo | Ratio | Estado |
|-------|-------|-------|--------|
| #212529 (texto principal) | #ffffff | 15.4:1 | AA |
| #6c757d (texto secundario) | #ffffff | 4.7:1 | AA (texto normal, mínimo 4.5:1) |
| #ffffff (texto de botón) | #1c6ef2 | 4.6:1 | AA |
| #5a9cf8 (acento) | #10151d (fondo oscuro) | 6.6:1 | AA |
| #1c6ef2 (acento) | #10151d (fondo oscuro) | 4.0:1 | No cumple 4.5:1 para texto normal |

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | En dark mode, para texto sobre #10151d usar #5a9cf8 en lugar de #1c6ef2 (4.0:1 frente a 6.6:1) |
| R2 | Evitar font-size arbitrario — usar los tokens de tamaño del DSO |
| R3 | Para padding y gap, usar los tokens de espaciado del DSO en lugar de px arbitrarios |
| R4 | Aplicar estos principios ANTES de generar código de un nuevo Panel o WebPanel |
