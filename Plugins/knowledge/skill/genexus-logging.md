<!-- skill -->
# Logging — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "agrega logging a..."
- "registra en el log cuando ocurre un error en..."
- "quiero trazabilidad de esta operación"
- "agrega Log.Info / Log.Error / Log.Debug en..."
- "el catch necesita loguear el error"
- "agrega auditoría de log a este Procedure/WebPanel"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-logging-rag.md`

## Secuencia de herramientas

### Caso: Agregar logging a un Procedure existente
1. `check_object_exists` (objectName, objectType: "Procedure") → verificar existencia
2. `get_source_part` → leer código actual
3. Insertar llamadas `Log.Info(...)` / `Log.Error(...)` en los puntos apropiados. `Log` es estático: no hace falta declarar variable
4. `set_part_content` (objectName, objectType: "Procedure", partName: "SourcePart", content) → escribir código actualizado

### Caso: Agregar logging a un WebPanel (eventos)
1. `check_object_exists` (objectName, objectType: "WebPanel")
2. `get_events_part` → leer eventos actuales
3. Modificar o agregar evento con llamadas `Log.*` (sin declarar variable)
5. Modificar o agregar evento con llamadas de log
6. `add_event` (objectName, objectType: "WebPanel", eventName, eventCode) o `set_part_content` (objectName, objectType: "WebPanel", partName: "EventsPart", content — sobrescribe todos los eventos)

### Caso: Agregar log en bloque catch existente
1. `get_source_part` o `get_events_part` → leer código actual
2. Localizar los `Fail()` (o el `Else` de `Success()`) sin log
3. Agregar `Log.Error(...)` dentro de cada bloque de manejo de errores
4. `set_part_content` (objectName, objectType, partName: "SourcePart" o "EventsPart", content) → escribir código corregido

## Sintaxis (oficial)
- `Log.Write(<mensaje>[, <tópico>, <nivel>])`, con `LogLevel.DEBUG|INFO|WARNING|ERROR|FATAL` como nivel
- `Log.Debug`, `Log.Info`, `Log.Warning`, `Log.Error`, `Log.Fatal` → `(<mensaje>[, <tópico>])`
- Sin `&` delante: `Log` es un objeto estático
- Tópico sin `$` recibe el prefijo `GeneXusUserLog.`; con `$` se usa tal cual

## Ejemplo completo (Procedure)
```genexus
// SourcePart del Procedure CalcularFactura, con parm(in: &pPedidoId, out: &oExito);
&oExito = false
For Each Pedido
    where PedidoId = &pPedidoId
    &oExito = true
EndFor
If &oExito = false
    Log.Warning(Format("Pedido %1 no encontrado", Trim(Str(&pPedidoId))), "Ventas.Pedido.Calcular")
Else
    Log.Info(Format("Pedido %1 calculado", Trim(Str(&pPedidoId))), "Ventas.Pedido.Calcular")
EndIf
```

## Restricciones críticas
- Todo manejo de error debe registrar con `Log.Error(...)` o `Log.Warning(...)` antes de continuar
- Tópico recomendado: `Modulo.Componente.Operacion` (ej: `"Ventas.Factura.Calcular"`)
- NUNCA loguear datos sensibles: passwords, tokens, API keys, datos personales
- Preferir los métodos por nivel (`Log.Error()`) en lugar de `Log.Write()` salvo que haga falta el nivel como parámetro
- Incluir contexto en el mensaje: ID del registro, nombre del objeto, resultado
- Nivel `Debug` para desarrollo/diagnóstico, `Error` para fallos, `Fatal` solo para caídas críticas
