<!-- creado por RAMP -->
# Logging RAG — GeneXus

## Definición
Sistema de trazabilidad de la aplicación usando el objeto externo `GeneXus.Log`. Permite registrar eventos, errores y auditoría en archivos de log o base de datos.

## Declaración
No se declara variable. `Log` es un objeto estático: se llama directamente, sin `&` y sin instanciarlo.

## Métodos disponibles
```genexus
Log.Write("Mensaje", "Modulo.Componente.Operacion", LogLevel.INFO)   // nivel opcional
Log.Debug("Mensaje de diagnóstico detallado", "Modulo.Componente.Operacion")
Log.Info("Operación completada correctamente", "Modulo.Componente.Operacion")
Log.Warning("Situación inesperada pero controlada", "Modulo.Componente.Operacion")
Log.Error("Error en la ejecución; ver detalles", "Modulo.Componente.Operacion")
Log.Fatal("Error crítico; aplicación no puede continuar", "Modulo.Componente.Operacion")
```
Sintaxis: `Log.Write(<mensaje>[, <tópico>, <nivel>])`; `Log.Info(<mensaje>[, <tópico>])` y los demás métodos
igual, sin nivel. El tópico puede omitirse, pero se recomienda ponerlo. El mensaje es un literal, una variable o una
función que devuelve texto (p. ej. `Format("Pedido %1 no encontrado", Trim(Str(&pPedidoId)))`).
`LogLevel` tiene los valores DEBUG, INFO, WARNING, ERROR y FATAL.

## Niveles de severidad (menor → mayor)
`Debug` → `Info` → `Warning` → `Error` → `Fatal`

## Tópicos
- Si el tópico empieza con `$`, se usa tal cual (`"$MiApp.Auth"`).
- Si no empieza con `$`, GeneXus antepone `GeneXusUserLog.` (`"Ventas.Factura"` queda como `GeneXusUserLog.Ventas.Factura`).
- Convención del proyecto: `Modulo.Componente.Operacion`, sin `$` para que el tópico quede con el prefijo.

## Ejemplo completo dentro de un Procedure
```genexus
// SourcePart del Procedure CalcularFactura
// parm(in: &pPedidoId, out: &oExito);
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
Fuente: documentación oficial de GeneXus, objeto externo Log (https://docs.genexus.com) y función Format.

## Reglas de buenas prácticas
- No loguear datos sensibles (passwords, tokens, datos personales)
- Incluir siempre contexto: objeto involucrado, ID del registro, resultado
- Usar nivel `Error` o `Fatal` para excepciones de negocio y técnicas
- En los `catch` o manejo de errores: **siempre** loguear antes de continuar

