<!-- creado por RAMP -->
---
depends_on: [genexus-transaction-rag.md]
---
# Business Component (BC) en GeneXus

## ¿Qué es un Business Component?
Un Business Component (BC) es una forma de exponer una Transaction como una API programática, permitiendo crear, leer, actualizar y eliminar registros desde código GeneXus con validaciones y triggers incluidos.

## Principios Fundamentales
- Encapsulamiento: toda la lógica de CRUD está centralizada, las Rules se ejecutan automáticamente, los triggers se disparan en los puntos apropiados.
- Abstracción de persistencia: no es necesario SQL explícito para operaciones básicas, el mapeo objeto-relacional es automático.

## Ciclo de Vida
1. **Instanciación**: `new()` crea una instancia.
2. **Carga (opcional)**: `Load()` puebla con datos existentes.
3. **Modificación**: establecer valores de atributos.
4. **Validación**: Rules se ejecutan automáticamente.
5. **Triggers**: BeforeInsert/Update/Delete se disparan.
6. **Persistencia**: INSERT/UPDATE/DELETE físico.
7. **Triggers posteriores**: AfterInsert/Update/Delete.
8. **Verificación**: `Success()`, `Failed()`, `GetErrors()`.

## Métodos Principales
- **Load()**: carga por PK o condiciones adicionales. Retorna bool.
- **Save()**: determina INSERT vs UPDATE automáticamente, ejecuta el pipeline completo (Rules → Triggers → DB). Retorna bool.
- **Delete()**: solo si la instancia está cargada. Retorna bool.

## Propiedades de Estado
- `IsEmpty()`: true si no tiene datos.
- `Loaded`: true si se cargó de la BD.
- `Success()` / `Failed()`: resultado de la última operación.
- `GetErrors()`, `GetMessages()`, `GetWarnings()`: colecciones de diagnóstico.

## Transacciones (LUW)
Los BC operan dentro de una Unidad de Trabajo de GeneXus. Se necesita `Commit` explícito para persistir y `Rollback` para deshacer.

## Relación con Transaction
Un BC **no es un tipo independiente**. Es una Transaction con `BusinessComponent = true`. Para habilitarlo: `transaction.SetPropertyValue("idISBUSINESSCOMPONENT", true); transaction.Save();`

## Ejemplos prácticos

### Crear un registro nuevo
```
&cliente = new()                        // instanciar el BC
&cliente.ClienteNombre = &nombre        // setear atributos
&cliente.ClienteActivo = true

If &cliente.Save()                      // Save() = INSERT (es nuevo)
    Commit                              // confirmar transacción
Else
    For &err in &cliente.GetErrors()    // manejar errores
        msg = &err.Description
    EndFor
    Rollback
EndIf
```

### Cargar y modificar un registro existente
```
&cliente = new()
If &cliente.Load(&ClienteId)            // Load() = SELECT por PK
    &cliente.ClienteNombre = &nuevoNombre
    If &cliente.Save()                  // Save() = UPDATE (ya existe)
        Commit
    Else
        Rollback
    EndIf
Else
    msg = 'Cliente no encontrado'
EndIf
```

### Eliminar un registro
```
&cliente = new()
If &cliente.Load(&ClienteId)
    If &cliente.Delete()
        Commit
    Else
        Rollback
    EndIf
EndIf
```
