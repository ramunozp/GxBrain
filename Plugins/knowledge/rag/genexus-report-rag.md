<!-- creado por RAMP -->
# Report RAG — GeneXus

## ¿Qué es un Report?
Objeto de salida impresa/PDF que presenta datos estructurados en bandas.

## Sintaxis
La documentación de GeneXus 18 consultada no define `PrintBlock` ni las bandas (Title, Header, Detail, Footer, Summary). No escribir esa sintaxis como código: leer primero el contenido actual con `get_source_part` y modificar solo lo que ya existe, o pedir al usuario la sintaxis confirmada en el IDE.

## Partes del objeto
- SourcePart: código del reporte (`get_source_part` / `set_part_content`).
- RulesPart: reglas, por ejemplo `Output` y `parm`.
- VariablesPart: variables, con `get_variables_part` y `add_variable`.
- Sin EventsPart ni WebFormPart.

## Buenas prácticas
- Variables con nombres descriptivos.

## Fuente
Tools de GxBrain (partes válidas por tipo). La sintaxis de bandas no tiene fuente verificada.
