<!-- creado por RAMP -->
# Document RAG — GeneXus

## Definición
El objeto `Document` guarda **documentación** dentro de la KB, con contenido en Markdown (por ejemplo, un inventario de objetos o una guía). No es un generador de PDF/DOCX a partir de plantillas.

## Reglas
- Solo puede definirse en el **Root Module** (no en folders ni en módulos con nombre).
- El contenido es Markdown; los marcadores de datos dinámicos deben ser explícitos y tener una fuente de datos enlazada.

## Herramientas relacionadas
`generate_kb_documentation` y `save_kb_documentation` generan/guardan documentación de la KB.

## Fuente
Nexa `object-document.md`. La descripción previa ("generación de documentos PDF/DOCX/HTML desde plantillas") no coincidía con esa fuente y se retiró.
