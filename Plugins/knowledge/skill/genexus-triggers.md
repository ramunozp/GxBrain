<!-- skill -->
# Triggers — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "agrega un trigger BeforeInsert/BeforeUpdate/BeforeDelete a..."
- "quiero ejecutar código antes/después de guardar en la Transaction"
- "la Transaction necesita auditoría automática al insertar/actualizar"
- "agrega fecha de creación/modificación automáticamente"
- "valida integridad referencial antes de eliminar"
- "el AfterInsert debe notificar/actualizar contadores"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-triggers-rag.md`

## Secuencia de herramientas

### Caso: Agregar trigger a una Transaction existente
1. `check_object_exists` (objectName, objectType: "Transaction") → verificar existencia
2. `get_events_part` (objectName, "Transaction") → leer triggers/eventos actuales
3. `add_event` (objectName, "Transaction", eventName, eventCode)
   - eventName: "BeforeInsert", "AfterInsert", "BeforeUpdate", "AfterUpdate", "BeforeDelete", "AfterDelete"
   - Agrega SIN borrar triggers existentes

### Caso: Reemplazar o reorganizar todos los triggers
1. `check_object_exists` (objectName, "Transaction")
2. `get_events_part` → leer contenido completo actual
3. Construir nuevo contenido con TODOS los triggers (existentes + nuevos)
4. `set_part_content` (part: "events") → contenido envuelto en `Event <nombre>\n  <código>\nEndEvent`

### Caso: Agregar variables auxiliares que el trigger necesita
1. `get_variables_part` → verificar variables requeridas
2. `add_variable` o `add_sdt_variable` por cada variable faltante
3. Luego proceder con `add_event`

## Validación obligatoria
Aplicar `knowledge/standards/trigger_standard.md` — Fase Red antes de escribir, Fase Green si GeneXus rechaza.

## Restricciones críticas
- Triggers solo en Transactions — WebPanels y Panels usan Events normales
- BeforeInsert: lugar correcto para valores por defecto (`&FechaCreacion = now()`, estado inicial)
- BeforeUpdate: lugar correcto para auditoría (`&FechaModificacion = now()`)
- AfterInsert / AfterUpdate: NO modificar el mismo registro (riesgo de recursión infinita)
- BeforeDelete: lugar correcto para validar integridad referencial con `stop`
- Lógica pesada en triggers → delegar a `Call 'NombreProcedure'`
- `stop` en trigger Before cancela la operación; en trigger After NO tiene efecto
