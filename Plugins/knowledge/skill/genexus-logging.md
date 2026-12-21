<!-- skill -->
# Logging — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "agrega logging a..."
- "registra en el log cuando ocurre un error en..."
- "quiero trazabilidad de esta operación"
- "agrega &Log.Info / &Log.Error / &Log.Debug en..."
- "el catch necesita loguear el error"
- "agrega auditoría de log a este Procedure/WebPanel"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-logging-rag.md`

## Secuencia de herramientas

### Caso: Agregar logging a un Procedure existente
1. `check_object_exists` (objectName, objectType: "Procedure") → verificar existencia
2. `get_variables_part` → verificar si `&Log` ya está declarada
3. Si `&Log` no existe: `add_sdt_variable` o `add_variable` con tipo Log del ExternalObject GeneXus.Log
4. `get_source_part` → leer código actual
5. Insertar llamadas `&Log.Info(...)` / `&Log.Error(...)` en los puntos apropiados
6. `set_part_content` (objectName, objectType: "Procedure", partName: "SourcePart", content) → escribir código actualizado

### Caso: Agregar logging a un WebPanel (eventos)
1. `check_object_exists` (objectName, objectType: "WebPanel")
2. `get_variables_part` → verificar si `&Log` ya está declarada
3. Si falta: agregar `&Log`
4. `get_events_part` → leer eventos actuales
5. Modificar o agregar evento con llamadas de log
6. `add_event` (objectName, objectType: "WebPanel", eventName, eventCode) o `set_part_content` (objectName, objectType: "WebPanel", partName: "EventsPart", content — sobrescribe todos los eventos)

### Caso: Agregar log en bloque catch existente
1. `get_source_part` o `get_events_part` → leer código actual
2. Localizar bloques `Catch` sin log
3. Agregar `&Log.Error(...)` dentro de cada Catch
4. `set_part_content` (objectName, objectType, partName: "SourcePart" o "EventsPart", content) → escribir código corregido

## Restricciones críticas
- Todo bloque `Catch` DEBE tener al menos una llamada a `&Log.Error(...)` o `&Log.Warning(...)`
- Formato de tópico obligatorio: `Modulo.Componente.Operacion` (ej: `"Ventas.Factura.Calcular"`)
- NUNCA loguear datos sensibles: passwords, tokens, API keys, datos personales
- Preferir métodos especializados: `&Log.Error()` en lugar de `&Log.Write()`
- Incluir contexto en el mensaje: ID del registro, nombre del objeto, resultado
- Nivel `Debug` para desarrollo/diagnóstico, `Error` para fallos, `Fatal` solo para caídas críticas
