<!-- skill -->
# Messages — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "agrega mensajes a..."
- "quiero mostrar un mensaje de error/warning/info en..."
- "necesito manejar mensajes en..."
- "agrega &Messages y &Message a..."
- "el código usa msg() — convertir a Messages estructurados"
- "verifica Success() después de Save()"
- "muestra los errores del BC"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-messages-rag.md`

## Secuencia de herramientas

### Caso: Agregar manejo de mensajes a un objeto existente

1. `check_object_exists` (objectName, objectType) → confirmar existencia
2. `get_variables_part` (objectName) → verificar si `&Message` y `&Messages` ya existen
3. Si `&Message` falta:
   ```text
   add_sdt_variable(
     objectName: "[nombre]",
     variableName: "Message",
     sdtName: "Messages.Message",
     sdtModule: "GeneXus.Common",
     isCollection: false,
     description: "Mensaje individual (Id, Type, Description) para reportar resultados"
   )
   ```
4. Si `&Messages` falta:
   ```text
   add_sdt_variable(
     objectName: "[nombre]",
     variableName: "Messages",
     sdtName: "Messages",
     sdtModule: "GeneXus.Common",
     isCollection: false,
     description: "Colección de mensajes acumulados durante la operación"
   )
   ```
5. Leer el part donde irá el código:
   - Procedure → `get_source_part`
   - WebPanel/Transaction → `get_events_part`
6. Construir bloque de mensaje (ver RAG para estructura exacta)
7. `set_part_content` (objectName, partName: "SourcePart" o "EventsPart", content: código actualizado)

### Caso: Verificar Success() después de Save() o BC

1. `get_source_part` o `get_events_part` → leer código actual
2. Localizar llamadas `Save()` sin bloque `If Success()`
3. Envolver con patrón (ver RAG sección "Verificación de Success")
4. `set_part_content` → escribir código actualizado

### Caso: Convertir msg() a Messages estructurado

1. `get_source_part` / `get_events_part` → leer código actual
2. Localizar todas las ocurrencias de `msg(...)` con datos dinámicos
3. Aplicar corrección C1 del standard (ver Restricciones)
4. Verificar variables declaradas → `add_sdt_variable` si faltan
5. `set_part_content` → escribir código actualizado

| Regla | Descripción |
|-------|-------------|
| R1 | `msg('texto')` muestra mensaje temporal — NO agrega a colección `&Messages` |
| R2 | Orden obligatorio: `&Message = new()` → asignar Id, Type, Description → `&Messages.Add(&Message)` |
| R3 | `&Message` debe ser tipo `Messages.Message, GeneXus.Common` — usar `add_sdt_variable` |
| R4 | `&Messages` debe ser tipo `Messages, GeneXus.Common` — ya es una colección: usar `add_sdt_variable` con `isCollection: false` (nunca `Collection = 'True'`) |
| R5 | Los 3 campos son requeridos: `Id` (con prefijo `!`), `Type` (`MessageTypes.*`), `Description` |
| R6 | `MessageTypes` válidos: `Error`, `Warning`, `Info`, `Debug` |
