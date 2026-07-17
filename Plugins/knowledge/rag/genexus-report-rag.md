<!-- creado por RAMP -->
# Report RAG — GeneXus

## ¿Qué es un Report?
Objeto de salida impresa/PDF que presenta datos estructurados en bandas.

## Sintaxis
Report Name
    PrintBlock
        Band Title
            // contenido de titulo
        EndBand
        Band Header
            // contenido de encabezado
        EndBand
        Band Detail
            // contenido por registro
        EndBand
        Band Footer
            // contenido de pie
        EndBand
        Band Summary
            // contenido de resumen
        EndBand
    EndPrintBlock

## Partes del objeto
- SourcePart: codigo del reporte
- RulesPart: reglas (Output, parm)
- VariablesPart: variables del reporte
- Sin EventsPart, sin WebFormPart

## Buenas practicas
- Al menos una banda (Detail obligatoria)
- Formato de salida definido (PDF, impresora, pantalla)
- Variables con nombres descriptivos
