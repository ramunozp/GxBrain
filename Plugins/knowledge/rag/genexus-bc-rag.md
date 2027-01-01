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
8. **Verificación**: `Success()` o `Fail()`, y `GetMessages()`.

## Métodos Principales
Load, Save y Delete no devuelven un valor útil: después de cada uno se evalúa `Success()` o `Fail()`.
- **Load(&pk...)**: carga por clave primaria (simple o compuesta).
- **Save()**: decide INSERT o UPDATE según exista el registro; ejecuta las reglas de la Transaction y falla si hay errores de validación.
- **Delete()**: elimina el registro cargado.
- **Insert()** / **Update()**: fuerzan INSERT (falla si ya existe) o UPDATE (falla si no existe); devuelven Boolean.
- **InsertOrUpdate()**: inserta o actualiza; devuelve Boolean.
- **Check()**: ejecuta reglas y validaciones sin guardar.
- **GetOldValue()** por atributo: `&cliente.ClienteNombre.GetOldValue()` devuelve el valor anterior a la modificación en memoria.

## Propiedades de Estado
- `IsEmpty()`: true si no tiene datos.
- `Loaded`: true si se cargó de la BD.
- `Success()` / `Failed()`: resultado de la última operación.
- `GetMessages()`: colección de mensajes (SDT `Messages`) de la última operación.

## Transacciones (LUW)
Los BC operan dentro de una Unidad de Trabajo de GeneXus. `Save()` no confirma por sí solo: el ejemplo oficial llama `Commit` si `Success()` es verdadero y `Rollback` si no [Ref-Reglas].

## Reglas de validación (Error ... IF)
Las reglas de validación van en la Transaction. Se ejecutan al `Save()` o `Check()` del BC; después se leen con `GetMessages()`.
```genexus
// Regla de Transaction: termina en ';'
Error(!"El nombre es obligatorio") IF AttractionName.IsEmpty();
```
No existe un bloque `Rule` con `When` ni con `stop` (ver `genexus-sintaxis-rag.md`).

## Relación con Transaction
Un BC **no es un tipo independiente**. Es una Transaction con `BusinessComponent = true`. Para habilitarlo: `transaction.SetPropertyValue("idISBUSINESSCOMPONENT", true); transaction.Save();`

## Ejemplos prácticos

### Crear un registro nuevo
```
&cliente = new()                        // instanciar el BC
&cliente.ClienteNombre = &nombre        // setear atributos
&cliente.ClienteActivo = true

&cliente.Save()                         // Save() = INSERT (es nuevo)
If &cliente.Success()
    Commit                              // confirmar transacción
Else
    msg(Format(!"Error: %1", &cliente.GetMessages().ToJson()), status)   // manejar errores
    Rollback
EndIf
```

### Cargar y modificar un registro existente
```
&cliente = new()
&cliente.Load(&ClienteId)               // Load() = SELECT por PK
If &cliente.Success()
    &cliente.ClienteNombre = &nuevoNombre
    &cliente.Save()                     // Save() = UPDATE (ya existe)
    If &cliente.Success()
        Commit
    Else
        Rollback
    EndIf
Else
    msg(!"Cliente no encontrado", status)
EndIf
```

### Eliminar un registro
```
&cliente = new()
&cliente.Load(&ClienteId)
If &cliente.Success()
    &cliente.Delete()
    If &cliente.Success()
        Commit
    Else
        Rollback
    EndIf
EndIf
```
