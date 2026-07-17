# Logging — Registro de eventos y tracing

## Definicion
GeneXus provee multiples mecanismos de logging para debug y produccion.

## Mecanismos
1. **msg()**: Mensajes al usuario en runtime
2. **&Log (GeneXus.Common.Log)**: API estructurada
3. **Debug()**: Consola de GeneXus IDE
4. **Console**: Output en aplicaciones web

## Niveles de log
| Nivel | Uso | En produccion |
|-------|-----|---------------|
| DEBUG | Tracing detallado | No |
| INFO | Eventos normales | Si |
| WARNING | Situaciones anomalous | Si |
| ERROR | Fallos recoverable | Si |

## Ejemplo
```genexus
&Log.Write("Inicio proceso")
&Log.Error("Error en conexion: " + &error.Message)
```

## Best Practices
- No hardcodear msgs de debug en produccion
- Usar niveles apropiados
- No loguear passwords ni datos sensibles
- Configurar log rotation

## Keywords
Log, msg, Debug, Error, Info, Warning, Trace, Write, Console