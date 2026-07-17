<!-- creado por RAMP -->
# API Object RAG — GeneXus

## Definición
Procedure con anotaciones REST que expone funcionalidad como servicio web.

## Ejemplo
```geneexus
Procedure ClientesAPI
  [RestPath("/api/v1/clientes")]
  [Description("CRUD de clientes")]
  [SecurityPermission("READ_CLIENTES")]
  Parm(in:&id, out:&resultado);
  &RestCode = 200
  &resultado = &cliente.ToJson()
```

## Variables de sistema
&RestCode (HTTP), &RestServiceName (nombre), &RestError (error)
