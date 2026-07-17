<!-- creado por RAMP -->
# Logging RAG — GeneXus

## Definición
Sistema de trazabilidad de la aplicación usando el objeto externo `GeneXus.Log`. Permite registrar eventos, errores y auditoría en archivos de log o base de datos.

## Declaración
```genexus
// Variable basada en ExternalObject GeneXus.Log
&Log  // tipo: GeneXus.Log (ExternalObject)
```

## Métodos disponibles
```genexus
&Log.Debug("Mensaje de diagnóstico detallado")
&Log.Info("Operación completada correctamente")
&Log.Warning("Situación inesperada pero controlada")
&Log.Error("Error en la ejecución; ver detalles")
&Log.Fatal("Error crítico; aplicación no puede continuar")
```

## Niveles de severidad (menor → mayor)
`Debug` → `Info` → `Warning` → `Error` → `Fatal`

## Convención de tópicos
```genexus
// Formato: Modulo.Componente.Operacion
&Log.Info("Clientes.CRUD.Crear: cliente creado con ID = " + &ClienteId.ToString())
&Log.Error("Pagos.Procesador.Autorizar: timeout al llamar gateway")
```

## Reglas de buenas prácticas
- No loguear datos sensibles (passwords, tokens, datos personales)
- Incluir siempre contexto: objeto involucrado, ID del registro, resultado
- Usar nivel `Error` o `Fatal` para excepciones de negocio y técnicas
- En los `catch` o manejo de errores: **siempre** loguear antes de continuar

## Referencias
- Standard: `knowledge/standards/logging_standard.md`
