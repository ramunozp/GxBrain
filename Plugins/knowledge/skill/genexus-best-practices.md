<!-- skill -->
# Best Practices GeneXus — Skill de Auditoría

## Triggers
Activar cuando el usuario pide:
- "revisa buenas prácticas en [objeto]"
- "audita el código de [objeto]"
- "este código tiene problemas?"
- "mejora la calidad de [objeto]"
- "hay antipatrones en [objeto]?"
- "aplica buenas prácticas a [objeto]"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-best-practices-rag.md`

## Secuencia de herramientas

### Caso: Auditar código de un objeto
1. `check_object_exists` (objectName, objectType) → confirmar existencia
2. Leer parts relevantes según tipo:
   - Procedure: `get_source_part` + `get_rules_part`
   - WebPanel / Panel: `get_events_part` + `get_rules_part`
   - Transaction: `get_rules_part` + `get_events_part`
3. Analizar el contenido contra el checklist de validación
4. Reportar hallazgos: antipatrones detectados, sugerencias de mejora

### Caso: Aplicar corrección de best practice
1. Leer código actual con la part correspondiente
2. Redactar versión corregida aplicando el principio infringido
3. Confirmar con el usuario antes de aplicar
4. `set_part_content` (objectName, partName, content: código corregido)
5. Confirmar al usuario qué antipatrón se corrigió

## Checklist de validación

| Área | Regla |
|------|-------|
| Arquitectura | Lógica de negocio en Procedures — no en WebPanels |
| Nombres | PascalCase en objetos y variables (sin prefijo `v_`); `&p` en in, `&o` en out |
| Validación | Parámetros validados antes de procesar |
| Errores | `Success()`/`Fail()` tras cada operación de un BC, con `Log.Error`; en reglas, `Error('texto') if <condición>;` |
| Performance | Sin N+1; índices en campos buscados; paginación en listas grandes |
| Seguridad | Sin entrada sin validar; sin datos sensibles en respuestas |
| Reutilización | WebComponents para UI repetida; Procedures para lógica compartida |

## Antipatrones a detectar

| Antipatrón | Síntoma en código | Corrección |
|-----------|-------------------|-----------|
| Lógica en WebPanel | ForEach con 20+ líneas en evento | Mover a Procedure |
| Parámetros sin validar | `parm(in: &pX)` sin If check | Agregar validación de nulidad y rango |
| Trigger con lógica pesada | AfterInsert con For each + calls | Trigger simple + Call Procedure |
| Duplicación de UI | Edit con misma lógica en 10 WebPanels | Crear WebComponent |
| N+1 en For each anidado | For each dentro de For each | Usar join implícito o DataProvider |

## Restricciones críticas

| Regla | Descripción |
|-------|-------------|
| R1 | Solo reportar hallazgos basados en código leído — no inventar |
| R2 | Antes de modificar: confirmar con el usuario qué correcciones aplicar |
| R3 | `set_part_content` reemplaza TODO el contenido — leer siempre antes de escribir |
| R4 | No aplicar correcciones que cambien la lógica de negocio sin validación explícita |
