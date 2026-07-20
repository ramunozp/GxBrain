<!-- creado por RAMP -->
# Transaction RAG — GeneXus

## Definición
Una Transaction representa una entidad del mundo real mapeada a una o más tablas en base de datos. GeneXus normaliza automáticamente a 3NF.

## Sintaxis
```genexus
Transaction <name>
{
    <attributes>
    #Rules
        <rules>
    #End
    #Events
        <events>
    #End
    #Variables
        <variables>
    #End
    #Properties
        BusinessComponent = true
    #End
}
```

## Relaciones
- **STRONG**: FK entre Transactions separadas
- **WEAK**: Sublevel dentro de la misma Transaction

## For Each sobre un nivel subordinado (sublevel)
Verificado contra documentación oficial (`docs.genexus.com`, "Base Transaction in For each command", 2026-07-19)
— bug real reproducido: el modelo intentó `For Each <NombreDelNivel>` y `For Each <TablaAsociada>` como
`For Each` independientes (ambos con su propio `Where`) y GeneXus rechazó los dos con
`src0310: '<nombre>' is not a transaction or transaction level`.

**Un nivel subordinado NUNCA se itera con un `For Each` propio e independiente.** Siempre va ANIDADO
dentro del `For Each` del nivel padre, referenciado como `<Transaction>.<NivelName>` (con punto):

```genexus
For each Invoice
    // procesar cabecera
    For each Invoice.Line
        // procesar cada línea del nivel subordinado
    Endfor
Endfor
```

Para filtrar por la clave del padre (caso típico: sumar/recorrer las líneas de UN registro puntual del
padre, recibido por parámetro), el filtro va en el `Where` del `For Each` PADRE, no en el subordinado —
el subordinado ya queda acotado a las líneas de ese padre por la propia jerarquía:

```genexus
For each AsignacionViaje
    Where AsignacionViajeId = &pAsignacionViajeId
    For each AsignacionViaje.Entregas
        &oPesoTotalKg += EntrPesoKg
    Endfor
Endfor
```

- El nombre a usar en el `For Each` anidado es `<Transaction>.<NivelName>` — el `NivelName` es el que
  devuelve `get_transaction_levels` en el campo `levelName` (NO el `associatedTable`, que es el nombre
  físico de la tabla en base de datos y no sirve como blanco de `For Each`).
- Antes de escribir este patrón, confirmar SIEMPRE con `get_transaction_levels` sobre la Transaction
  padre cuál es el `levelName` real del nivel — no asumirlo por el nombre de la fase o la descripción
  del pedido.

## Convenciones
- PK: `<TransactionName>Id*`
- FK: `<ReferencedTransaction>Id`
- Descripción: un atributo con `!`
- Atributos FK con `[]` vacío (heredan tipo)

## Restricciones de creación programática (SDK)
- Una Transaction **no puede guardarse sin al menos un atributo clave** en su estructura. El SDK la rechaza en `Save()` si la estructura raíz está vacía.
- Patrón correcto: crear el atributo global con `Attribute.Create(model)`, agregarlo con `Structure.Root.AddAttribute(attr)`, marcar `trnAttr.IsKey = true`, luego `Save()`.
- La convención de PK es `<TransactionName>Id` de tipo NUMERIC.

## Business Component (BC)
- Un BC **no es un tipo de objeto independiente**. Es una Transaction existente con la propiedad `BusinessComponent = true` habilitada.
- Para habilitar BC: `transaction.SetPropertyValue("idISBUSINESSCOMPONENT", true); transaction.Save();`
- La propiedad `IsBusinessComponent` del SDK es de solo lectura; usar siempre `SetPropertyValue`.

## Referencias
- Fuente oficial: `nexa/references/object-transaction.md`
- Skill TDD: `skills-templates/skills/transaction_standard.md`


---

# Atributos en GeneXus

## ¿Qué es un Atributo?

Un atributo es una propiedad de una entidad que se persiste en la base de datos. Los atributos se definen a nivel de KB (Knowledge Base) y se usan en Transactions, WebPanels y Procedures.

## Definición de Atributos

### Sintaxis básica

```geneexus
Attribute <Nombre> [(<Longitud>)] [(<Decimales>)]
  [<Dominio>]
  [<TipoDato>]
  [<Valores>]  // Values: Valor1, Valor2, Valor3
```

### Ejemplos

```geneexus
Attribute ClienteNombre (100)       // String de 100 caracteres
Attribute TotalMonto (10.2)          // Numérico: 10 dígitos, 2 decimales
Attribute FechaNacimiento (Date)     // Fecha
Attribute EsActivo (Boolean)         // Booleano
Attribute EstadoCliente              // String (por defecto)
```

## Tipos de Datos

| Tipo | Descripción | Ejemplo |
|------|-------------|---------|
| `String` / `Character` | Cadena de texto | `ClienteNombre (100)` |
| `Numeric` | Valor numérico | `TotalMonto (10.2)` |
| `Date` | Fecha (sin hora) | `FechaNacimiento (Date)` |
| `DateTime` | Fecha y hora | `UltimoAcceso (DateTime)` |
| `Boolean` | Verdadero/Falso | `EsActivo (Boolean)` |
| `Blob` | Datos binarios | `FotoCliente (Blob)` |
| `VarChar` | String variable | `Descripcion` |
| `LongVarChar` | Texto largo | `Notas (LongVarChar)` |

## Atributos vs Variables

| Aspecto | Atributo | Variable |
|---------|----------|----------|
| Persistencia | Sí (base de datos) | No (en memoria) |
| Ámbito | KB global | Objeto local |
| Declaración | Nivel KB | Private Section |
| Prefijo | Ninguno | `v_` (por convención) |
| Tipo | Definido globalmente | Definido localmente |

## Atributos en Transactions

```geneexus
Transaction Cliente
  Id *
  ClienteNombre          // Atributo usado en Transaction
  ClienteEmail
  FechaRegistro (Date)
  EsActivo (Boolean)

  Private Section
    Variables
      v_contador (Numeric)  // Variable local, NO es atributo
```

## Atributos en WebPanel

```geneexus
WebPanel MiPanel
  Private Section
    Attributes
      ClienteNombre      // Atributo vinculado a la KB
      ClienteEmail

    Variables
      v_filtro           // Variable temporal, no persiste
```

## Dominios

Los dominios definen tipos reutilizables:

```geneexus
// Definir dominio
Domain EmailType (100)
Domain CodigoPostal (10)
Domain MontoMonetario (12.2)

// Usar dominio en atributo
Attribute ClienteEmail (EmailType)
Attribute Codigo (CodigoPostal)
Attribute TotalFactura (MontoMonetario)
```

## Valores enumerados

```geneexus
Attribute EstadoPedido
  Values: Pendiente, Confirmado, Enviado, Entregado, Cancelado

Attribute TipoCliente
  Values: Regular, Premium, VIP

Attribute ColorProducto
  Values: Rojo = 'R', Azul = 'A', Verde = 'V'
```

## Buenas prácticas

### ✓ DO:
- Nombres descriptivos en PascalCase: `ClienteNombre`, `TotalFactura`
- Usar dominios para tipos reutilizables: `EmailType`, `TelefonoType`
- Definir longitud adecuada: no demasiado corta ni excesiva
- Usar Values para opciones fijas: `EstadoPedido`

### ✗ DON'T:
- Atributos con nombres genéricos: `dato1`, `campo1`
- Longitud excesiva sin justificación: `Descripcion (10000)`
- Atributos calculados que pueden ser derivados
- Atributos duplicados en múltiples Transactions



---

# Fórmulas de Agregación en GeneXus

## Funciones disponibles

GeneXus provee 5 funciones de agregación para operaciones sobre conjuntos de datos:

- **Sum()**: Suma valores numéricos
- **Count()**: Cuenta registros
- **Avg()**: Promedio de valores
- **Max()**: Valor máximo
- **Min()**: Valor mínimo

## Sintaxis básica

```geneexus
&totalVentas = Sum(Venta.Monto, Venta.Activo = true)
&cantidad = Count(Cliente, Cliente.Pais = 'Chile')
&promedio = Avg(Producto.Precio, Producto.Categoria = 'Premium')
&maxPrecio = Max(Producto.Precio)
&minPrecio = Min(Producto.Precio)
```

## Ejemplo: DataProvider con agregaciones

```geneexus
DataProvider DashboardVentas
  Parm out:oDashboard (Collection of DashboardDto)

  Code
    return Cliente
    {
        Cliente.Id,
        Cliente.Nombre,
        TotalVentas = Sum(Venta.Monto where Venta.ClienteId = Cliente.Id),
        CantidadVentas = Count(Venta where Venta.ClienteId = Cliente.Id),
        PromedioTicket = Avg(Venta.Monto where Venta.ClienteId = Cliente.Id),
        MaxTicket = Max(Venta.Monto where Venta.ClienteId = Cliente.Id),
        MinTicket = Min(Venta.Monto where Venta.ClienteId = Cliente.Id)
    } order TotalVentas descending
```

## Filtro implícito por PK

```geneexus
// ❌ INCORRECTO: Sum dentro del For Each filtra por PK del registro actual
For Each Cliente
  &total = Sum(Venta.Monto)  // Solo suma montos de ESE cliente
  Print Cliente.Nombre, &total
EndFor

// ✅ CORRECTO: Usar Unique para romper filtro implícito
For Each Cliente
  Order Cliente.Nombre
  Unique Cliente.Nombre
  &total = Sum(Venta.Monto where Venta.ClienteId = Cliente.Id)
  Print Cliente.Nombre, &total
EndFor
```

## Group By con agregaciones

```geneexus
DataProvider VentasPorCategoria
  Parm out:oResultados (Collection of CategoriaDto)

  Code
    return Producto
    {
        Categoria = Producto.Categoria,
        TotalVentas = Sum(DetalleVenta.Cantidad * DetalleVenta.Precio
            where DetalleVenta.ProductoId = Producto.Id),
        CantidadProductos = Count(Producto)
    } group Producto.Categoria
```

## Buenas prácticas
- Group siempre con función de agregación asociada
- Máximo 1 nivel de anidación en fórmulas
- Filtros Where con atributos indexados para performance
- Usar Unique para romper filtro implícito por PK
- Fórmulas fuera del For Each evitan filtro implícito

## Errores comunes
- Group sin función de agregación → error de compilación
- Más de 1 nivel de anidación → la fórmula no se puede anidar más de 1 nivel
- Filtro implícito por PK sin Unique → resultados incorrectos
- Sum sobre campo VARCHAR → error de tipo
- Count sobre campo no numérico sin filtro → warning
- Avg sobre enteros sin decimales → pérdida de precisión
- **`Sum(iif(...), condición)` dentro de un For Each de Procedure** — error real observado (2026-07-19):
  `Wrong number of parameters: 'Sum' supports 1 parameters`. La documentación oficial no prohíbe
  expresiones como primer argumento de `Sum()`, así que esto puede ser una restricción puntual del
  parser en este contexto (For Each de Procedure) más que una regla general — no confirmado como ley,
  solo como comportamiento observado. Solución que SÍ funcionó (verificado, DryRun exitoso): reemplazar
  por dos llamadas separadas a `Sum(atributo, condición)`, una por cada rama de la condición, en vez de
  meter la condición dentro de un `iif()` como primer argumento.



---

# Eventos en GeneXus

## Definicion

Los eventos son bloques de codigo declarativo que permanecen inactivos hasta que son disparados por acciones del usuario o del sistema.

## Sintaxis general
~~~
Event <event-name>
	<event-code>
EndEvent
~~~

## Qualifiers (contexto)
- `[WEB]`: Solo en interfaz Web
- `[WIN]`: Solo en Windows GUI
- `[TEXT]`: Solo en interfaz texto
- `[BC]`: Solo como Business Component

Ejemplo con qualifier BC:
~~~
[BC]
{
	Event Start
		msg(!"[INFO] BC started", status)
	EndEvent
}
~~~

## Eventos por tipo de objeto

### WebPanel
~~~
Events
	Start      // Se ejecuta al cargar (primero)
	Load       // Despues de Start, datos listos
	Refresh    // Refresca pantalla sin perder estado
	Enter      // Procesa formulario (web)
	'<custom>' // Eventos de botones
~~~
Orden de ejecucion:
1. `Start`
2. `Refresh` → `<grid>.Refresh`
3. `Load` → `<grid>.Load` (una ejecucion por fila cargada)
4. Eventos de usuario: `Enter`, botones, control events

Control events (Web):
- `Click`: Click izquierdo
- `DblClick`: Doble click
- `IsValid`: Post-validacion
- `ControlValueChanged`: Despues de cambiar valor
- `ControlValueChanging(&arg)`: Durante cambio de valor

### Transaction
~~~
Events
	Start           // Al abrir la pantalla
	After Trn       // Despues de la transaccion
	Exit            // Al salir
	Insert/Update/Delete  // Dynamic Transaction only
~~~

### Panel (Mobile/Native)
~~~
Events
	ClientStart     // Inicializacion de variables de sesion
	Refresh         // Recarga de datos
	Back            // Navegacion hacia atras
~~~

Control events (Native):
- `Tap`: Toque corto
- `DoubleTap`: Dos toques rapidos
- `LongTap`: Toque y mantener
- `Swipe`: Deslizar
- `SwipeTop/SwipeLeft/SwipeRight/SwipeBottom`: Deslizar direccional
- `Drag`: Inicia operacion de arrastre
- `Drop(&arg)`: Recibe dato arrastrado

### Procedure
Los Procedures NO tienen eventos. Usan un bloque secuencial de codigo de arriba a abajo.

## Constraints
- Solo usar nombres de evento predefinidos segun tipo de objeto
- Qualifiers deben usar forma de bloque para eventos agrupados
- El codigo de evento NO debe usar punto y coma al final de statements
- Para eventos de `API`, NUNCA usar comandos de acceso directo a BD (`For each`, `New`, `Delete`, `Commit`, `Rollback`)

## Partes validas para UPDATE_SOURCE

| Valor `part` | Que actualiza | Objetos aplicables |
|-------------|---------------|-------------------|
| `"source"` | Events/Code | Procedure, WebPanel, Transaction, WebComponent, DataProvider |
| `"events"` | EventsPart | WebPanel, Transaction, WebComponent |
| `"rules"` | RulesPart | Transaction, WebPanel |
| `"conditions"` | ConditionsPart | Transaction, WebPanel |

### Reglas de contenido por part
- `part="source"` → SOLO el codigo nuevo, SIN wrappear en Event/EndEvent. Ej: `msg('hola')`
- `part="events"` → el codigo DEBE ir wrappeado en Event..EndEvent. Ej: `Event Start\n  msg('hola')\nEndEvent`
- `part="rules"` → SOLO la regla, sin wrappers. Ej: `parm(in:&x);`
- `part="conditions"` → SOLO la condicion, sin wrappers. Ej: `&x > 0;`

## Referencias
- Fuente: `genexuslabs/genexus-skills/nexa/references/common-events.md`
- Panel: `genexus-webpanel.md`



---

# Triggers en GenExus

Los triggers son bloques de código que se ejecutan automáticamente en puntos específicos del ciclo de vida de un objeto.

## Triggers por objeto

### WebPanel - Triggers (Eventos)

Los WebPanels no tienen "Triggers" en el sentido tradicional, sino **Eventos**:

```geneexus
WebPanel MiPanel
  Events
    Start                    // Se dispara al cargar la página
    Accept                   // Se dispara al presionar aceptar
    Cancel                   // Se dispara al presionar cancelar
    
    // Eventos personalizados
    OnBuscar
    OnLimpiar
    OnActualizar
```

**Flujo:**
1. Start se ejecuta
2. Usuario interactúa
3. Se disparan eventos personalizados según acciones
4. Accept o Cancel al final

### Transaction - Triggers

Las Transactions tienen triggers que se ejecutan automáticamente alrededor de operaciones CRUD:

```geneexus
Transaction Cliente
  Id *
  Nombre
  
  // Triggers INSERT
  Trigger BeforeInsert        // Antes de guardar (nuevo)
  Trigger AfterInsert         // Después de guardar (nuevo)
  
  // Triggers UPDATE
  Trigger BeforeUpdate        // Antes de guardar (actualización)
  Trigger AfterUpdate         // Después de guardar (actualización)
  
  // Triggers DELETE
  Trigger BeforeDelete        // Antes de eliminar
  Trigger AfterDelete         // Después de eliminar
```

#### Ejemplo: Transaction con Triggers

```geneexus
Transaction Pedido
  Id *
  ClienteId *
  FechaPedido (Date)
  TotalMonto (Numeric)
  EstadoAuditoria
  FechaCreación (Date)
  FechaActualización (Date)
  
  // Trigger: Antes de insertar
  Trigger BeforeInsert
    Code
      &FechaCreación = now()
      &FechaActualización = now()
      &EstadoAuditoria = 'Creado'

  // Trigger: Después de insertar
  Trigger AfterInsert
    Code
      // Actualizar estadísticas del cliente
      Call 'ActualizarEstadísticasCliente' receiving &ClienteId
      
      // Enviar notificación
      Call 'EnviarNotificación' receiving 'Pedido creado', &Id

  // Trigger: Antes de actualizar
  Trigger BeforeUpdate
    Code
      &FechaActualización = now()
      &EstadoAuditoria = 'Actualizado'
      
      // Validar que se está permitida la actualización
      If &TotalMonto <= 0
        msg = 'Monto debe ser positivo'
        stop  // Detiene la actualización
      EndIf

  // Trigger: Después de actualizar
  Trigger AfterUpdate
    Code
      Call 'LoguearCambio' receiving &Id, 'Actualizado'

  // Trigger: Antes de eliminar
  Trigger BeforeDelete
    Code
      // Validar que se pueda eliminar
      If &TotalMonto > 1000
        msg = 'No se pueden eliminar pedidos > 1000'
        stop
      EndIf

  // Trigger: Después de eliminar
  Trigger AfterDelete
    Code
      Call 'LoguearCambio' receiving &Id, 'Eliminado'
```

### Procedure - Sin Triggers

Los Procedures **NO tienen triggers**. Son bloques de lógica pura que se ejecutan completamente cuando son llamados.

```geneexus
Procedure MiProcedure
  Parm in:pValor
  Parm out:oResultado
  
  Private Section
    Variables
      v_temp

  Code
    // Este código se ejecuta completamente
    // No hay puntos de interrupción
    &v_temp = &pValor * 2
    &oResultado = &v_temp
    
    Return  // Salir explícitamente si es necesario
```

### WebComponent - Eventos

Los WebComponents tienen eventos similares a los WebPanels:

```geneexus
WebComponent MiComponente
  Parm in:pDato
  
  Events
    Start                    // Se ejecuta al embeber
    OnDataChange            // Cuando cambia un dato
    OnClick                 // Cuando hace click
    OnBlur                  // Cuando pierde foco
    OnFocus                 // Cuando gana foco
```

## Pipeline Exacto de Persistencia

### Orden Secuencial Obligatorio

```
Usuario presiona ACCEPT
           ↓
    RULES ejecutan
           ↓
    ¿Rules válidas?
           ├─ No → mostrar errores, STOP
           └─ Sí ↓
    Trigger BeforeInsert / BeforeUpdate / BeforeDelete
           ↓
    ¿Trigger OK?
           ├─ No → mostrar msg, STOP
           └─ Sí ↓
    OPERACIÓN FÍSICA DB (INSERT / UPDATE / DELETE)
           ↓
    Trigger AfterInsert / AfterUpdate / AfterDelete
           ↓
    Cerrar pantalla
```

Resumen simplificado:
1. **Rules** — Validación (antes de cualquier trigger)
2. **BeforeInsert/BeforeUpdate/BeforeDelete** — Trigger previo a DB
3. **Operación Física DB** — INSERT/UPDATE/DELETE real
4. **AfterInsert/AfterUpdate/AfterDelete** — Trigger posterior a DB

---

## 1. Rules - Capa de Validación

Las Rules se ejecutan **antes** de cualquier trigger. Si fallan, detienen el pipeline con `stop`.

```geneexus
Transaction Producto
  Id *
  Nombre
  Email
  Monto (Numeric)
  CategoriaId
  
  Rules
    // Validación de campos requeridos
    Rule 'ValidarNombre'
      When &Nombre.IsEmpty()
        msg = 'El nombre es requerido'

    // Validación de rango
    Rule 'ValidarMonto'
      When &Monto < 0
        msg = 'El monto no puede ser negativo'

    // Validación de formato
    Rule 'ValidarEmail'
      When not &Email.Contains('@')
        msg = 'Email inválido'

    // Validación de unicidad (verificar duplicados)
    Rule 'ValidarUnicidad'
      When &Nombre.IsEmpty() = False
        For each Producto
          Where Nombre = &Nombre
          Where Id <> &Id
            msg = 'El nombre ya existe'
            stop
        EndFor

    // Validación de referencia integridad
    Rule 'ValidarCategoria'
      When &CategoriaId.IsEmpty() = False
        For each Categoria
          Where Id = &CategoriaId
            Exit  // Existe, todo bien
        EndFor
        msg = 'Categoría no existe'
```

### Flujo con validación de Rules

```geneexus
Procedure GuardarProducto
  Parm in:&Nombre, in:&Monto, in:&Email, in:&CategoriaId
  
  Code
    &Producto = new Producto()
    &Producto.Nombre = &Nombre
    &Producto.Monto = &Monto
    &Producto.Email = &Email
    &Producto.CategoriaId = &CategoriaId
    
    // Al ejecutar Save() se disparan Rules automáticamente
    &Producto.Save()
    
    // Si Rules fallaron, Success() = False
    If &Producto.Success()
      Commit
    Else
      Rollback
      &Errores = &Producto.GetMessages()
    EndIf
```

---

## Desglose Detallado de Triggers por Operación

### BeforeInsert

Se ejecuta **ANTES** del INSERT en DB. Útil para valores por defecto, generación de códigos, y validaciones específicas de inserción.

```geneexus
Transaction Producto
  Id *
  Nombre
  Código
  Monto (Numeric)
  Estado
  FechaCreación (Date)
  FechaActualización (Date)
  CreadoPor
  Categoría

  Trigger BeforeInsert
    Code
      // Valores por defecto
      If &FechaCreación.IsEmpty()
        &FechaCreación = now()
      EndIf
      If &CreadoPor.IsEmpty()
        &CreadoPor = &UserId
      EndIf

      // Generación de código automático
      If &Código.IsEmpty()
        &Código = GenerateUniqueCode()
      EndIf

      // Validaciones adicionales específicas de INSERT
      If &Monto <= 0
        msg = 'Nueva entidad debe tener monto > 0'
        stop
      EndIf

      // Modificar datos antes de persistir
      &Estado = 'Nuevo'
      &FechaActualización = now()
```

### BeforeUpdate

Se ejecuta **ANTES** del UPDATE en DB. Útil para validar cambios, capturar valores anteriores, y auditoría de modificaciones.

```geneexus
  Trigger BeforeUpdate
    Code
      // Capturar valores anteriores
      &OldProducto = new Producto()
      &OldProducto.Load(&Id)

      // Validar cambios permitidos
      If &OldProducto.Código <> &Código
        msg = 'El código no puede cambiar'
        stop
      EndIf

      // Validar estado bloqueado
      If &OldProducto.Estado = 'Bloqueado' and &Monto <> &OldProducto.Monto
        msg = 'No puede cambiar monto en estado Bloqueado'
        stop
      EndIf

      // Actualizar campos de auditoría
      &FechaActualización = now()
      &UltimoUsuario = &UserId

      // Registrar cambios en auditoría
      &AuditLog = new AuditLog()
      &AuditLog.Action = 'UPDATE'
      &AuditLog.Table = 'Producto'
      &AuditLog.RecordId = &Id
      &AuditLog.UserId = &UserId
      &AuditLog.Timestamp = now()
      &AuditLog.Save()
```

### BeforeDelete

Se ejecuta **ANTES** del DELETE en DB. Útil para validar restricciones de integridad y hacer backup antes de eliminar.

```geneexus
  Trigger BeforeDelete
    Code
      // Validar que no tenga registros relacionados
      For each PedidoDetalle
        Where ProductoId = &Id
          msg = 'No puede eliminar, existen pedidos relacionados'
          stop
      EndFor

      // Validar estado bloqueado
      If &Estado = 'Bloqueado'
        msg = 'No puede eliminar productos en estado Bloqueado'
        stop
      EndIf

      // Hacer backup antes de eliminar
      &Backup = new ProductoBackup()
      &Backup.ProductoId = &Id
      &Backup.Nombre = &Nombre
      &Backup.Monto = &Monto
      &Backup.Estado = &Estado
      &Backup.EliminadoPor = &UserId
      &Backup.FechaEliminación = now()
      &Backup.Save()

      // Logging de eliminación
      &AuditLog = new AuditLog()
      &AuditLog.Action = 'DELETE'
      &AuditLog.Table = 'Producto'
      &AuditLog.RecordId = &Id
      &AuditLog.UserId = &UserId
      &AuditLog.Timestamp = now()
      &AuditLog.Save()
```

### AfterInsert

Se ejecuta **DESPUÉS** del INSERT en DB. Útil para crear registros relacionados, actualizar agregaciones, y notificaciones. No puede detener la operación (ya se persistió).

```geneexus
  Trigger AfterInsert
    Code
      // Crear registro de contador
      &Contador = new ContadorCategoría()
      &Contador.Categoría = &Categoría
      If &Contador.Find()
        &Contador.TotalProductos += 1
      Else
        &Contador.Categoría = &Categoría
        &Contador.TotalProductos = 1
      EndIf
      &Contador.Save()

      // Notificar creación
      &Notificación = new ColaNotificaciones()
      &Notificación.Type = 'PRODUCTO_CREADO'
      &Notificación.EntityId = &Id
      &Notificación.Message = 'Nuevo producto: ' + &Nombre
      &Notificación.CreatedAt = now()
      &Notificación.Save()
```

### AfterUpdate

Se ejecuta **DESPUÉS** del UPDATE en DB. Útil para detectar cambios en campos específicos y ajustar datos derivados.

```geneexus
  Trigger AfterUpdate
    Code
      // Detectar cambios en campos importantes
      &OldProducto = new Producto()
      &OldProducto.Load(&Id)

      If &OldProducto.Monto <> &Monto
        // Ajustar estadísticas de categoría
        &OldCatStats = new ContadorCategoría()
        &OldCatStats.Categoría = &OldProducto.Categoría
        If &OldCatStats.Find()
          &OldCatStats.TotalMonto -= &OldProducto.Monto
          &OldCatStats.Save()
        EndIf

        &NewCatStats = new ContadorCategoría()
        &NewCatStats.Categoría = &Categoría
        If &NewCatStats.Find()
          &NewCatStats.TotalMonto += &Monto
          &NewCatStats.Save()
        Else
          &NewCatStats.Categoría = &Categoría
          &NewCatStats.TotalMonto = &Monto
          &NewCatStats.TotalProductos = 1
          &NewCatStats.Save()
        EndIf
      EndIf

      If &OldProducto.Estado <> &Estado
        // Registrar cambio de estado
        &Historial = new HistorialEstado()
        &Historial.EntityId = &Id
        &Historial.EstadoAnterior = &OldProducto.Estado
        &Historial.EstadoNuevo = &Estado
        &Historial.CambiadoPor = &UltimoUsuario
        &Historial.FechaCambio = now()
        &Historial.Save()
      EndIf
```

### AfterDelete

Se ejecuta **DESPUÉS** del DELETE en DB. Útil para limpiar registros relacionados y actualizar contadores.

```geneexus
  Trigger AfterDelete
    Code
      // Limpiar registros relacionados (si no hay cascada automática)
      For each ProductoLog
        Where ProductoId = &Id
          Delete(ProductoLog)
      EndFor

      // Actualizar contadores de categoría
      &CatStats = new ContadorCategoría()
      &CatStats.Categoría = &Categoría
      If &CatStats.Find()
        &CatStats.TotalProductos -= 1
        &CatStats.TotalMonto -= &Monto
        If &CatStats.TotalProductos = 0
          &CatStats.Delete()
        Else
          &CatStats.Save()
        EndIf
      EndIf

      // Registrar auditoría final
      &AuditLog = new AuditLog()
      &AuditLog.Action = 'DELETE_COMPLETED'
      &AuditLog.Table = 'Producto'
      &AuditLog.RecordId = &Id
      &AuditLog.Timestamp = now()
      &AuditLog.Save()
```

## Orden de ejecución en Transaction

```
Usuario presiona ACCEPT
           ↓
    RULES ejecutan
           ↓
    ¿Rules válidas?
           ├─ No → mostrar errores, STOP
           └─ Sí ↓
    Trigger BeforeInsert/BeforeUpdate
           ↓
    ¿Trigger OK?
           ├─ No → mostrar msg, STOP
           └─ Sí ↓
    BASE DE DATOS → INSERT/UPDATE
           ↓
    Trigger AfterInsert/AfterUpdate
           ↓
    Cerrar pantalla
```

## Casos de uso de Triggers

### 1. Auditoria - Track cambios

```geneexus
Trigger BeforeUpdate
  Code
    Call 'RegistrarAuditoria' receiving 
      &Id, 
      'ACTUALIZACIÓN',
      now(),
      &Nombre,
      &Email
```

### 2. Cascada de actualizaciones

```geneexus
Trigger AfterInsert
  Code
    // Cuando se crea un Pedido, actualizar contador de cliente
    Update Cliente
      Set TotalPedidos = TotalPedidos + 1
      Where Id = &ClienteId
```

### 3. Validaciones complejas

```geneexus
Trigger BeforeUpdate
  Code
    // Validar estado transicional
    If &EstadoAnterior = 'Cancelado' and &EstadoNuevo = 'Confirmado'
      msg = 'No se puede confirmar un pedido cancelado'
      stop
    EndIf
```

### 4. Notificaciones

```geneexus
Trigger AfterInsert
  Code
    Call 'EnviarEmail' receiving &Email, 'Bienvenido ' + &Nombre

Trigger AfterDelete
  Code
    Call 'EnviarNotificación' receiving 'Registro eliminado', &Id
```

### 5. Cálculos derivados

```geneexus
Trigger BeforeInsert
  Code
    // Calcular campos derivados antes de guardar
    &FechaCreación = now()
    &MontoImpuesto = &Monto * 0.21
    &MontoTotal = &Monto + &MontoImpuesto
```

## Best Practices

### ✓ DO:

1. **Mantener triggers simples**
   ```geneexus
   Trigger BeforeInsert
     Code
       &FechaCreación = now()
       &Estado = 'Activo'
   ```

2. **Usar triggers para lógica de persistencia**
   ```geneexus
   Trigger AfterInsert
     Code
       Call 'RegistrarEnBitácora' receiving &Id
   ```

3. **Validaciones en BeforeInsert/BeforeUpdate**
   ```geneexus
   Trigger BeforeInsert
     Code
       If &Email is null
         msg = 'Email requerido'
         stop
       EndIf
   ```

### ✗ DON'T:

1. **Lógica compleja en triggers**
   - Mover a Procedures si es muy complejo
   
2. **Llamadas a BD innecesarias**
   ```geneexus
   // Malo
   Trigger AfterInsert
     Code
       For each Venta where ClienteId = &ClienteId
         // Procesar todas las ventas
       EndFor
   ```

3. **Triggers que causan deadlocks**
   - Evitar actualizaciones circulares

4. **Triggers sin manejo de errores**
   ```geneexus
   Trigger AfterInsert
     Code
       Try
         Call 'APIExterna' receiving &data
       Catch ex
         // Manejar error sin romper la transacción
       EndTry
   ```

## Diferencias: Trigger vs Rule vs Evento

| Aspecto | Trigger | Rule | Evento |
|---------|---------|------|--------|
| **Cuándo** | Ciclo BD (Insert/Update/Delete) | Validación antes de persistencia | Acción del usuario |
| **Dónde** | Transaction | Cualquier objeto | WebPanel/WebComponent |
| **Puede detener** | Sí (stop) | Sí (stop) | No (solo navega) |
| **Orden** | Before → BD → After | Antes de Trigger | Según usuario |
| **Reutilizable** | No | Sí (en múltiples objetos) | No |

## Ejemplo completo: Pedido con Triggers

```geneexus
Transaction Pedido
  Id *
  ClienteId *
  FechaPedido (Date)
  TotalMonto (Numeric)
  Estado (Values: Pendiente, Confirmado, Enviado, Cancelado)
  FechaCreación (Date)
  FechaActualización (Date)
  
  // Regla de validación
  Rule 'ValidarMonto'
    When &TotalMonto <= 0
      msg = 'El monto debe ser positivo'

  // Evento de la interfaz
  Events
    Start
      &FechaPedido = today()
      &Estado = 'Pendiente'

  // Trigger Before Insert
  Trigger BeforeInsert
    Code
      &FechaCreación = now()
      &FechaActualización = now()

  // Trigger After Insert
  Trigger AfterInsert
    Code
      Try
        Call 'NotificarNuevoPedido' receiving &ClienteId, &Id
        Call 'ActualizarInventario' receiving &Id
      Catch ex
        // Log error pero no rompe
        log.error('Error en AfterInsert Pedido: ' + ex.message)
      EndTry

  // Trigger Before Update
  Trigger BeforeUpdate
    Code
      &FechaActualización = now()
      
      // Validación adicional
      If &Estado = 'Cancelado' and &TotalMonto > 5000
        msg = 'No se puede cancelar pedidos mayores a 5000'
        stop
      EndIf

  // Trigger After Update
  Trigger AfterUpdate
    Code
      If &Estado = 'Enviado'
        Call 'NotificarEnvío' receiving &ClienteId
      EndIf
      
      Call 'RegistrarAuditoria' receiving &Id, &Estado, now()
```

## Errores Comunes en Pipeline

### Error 1: Modificar Datos en AfterInsert/AfterUpdate

```geneexus
// ❌ INCORRECTO - DB ya fue persistido
Trigger AfterInsert
  Code
    &Estado = 'Completado'       // ← Demasiado tarde, ya en DB
    &Save()                      // ← No ejecutará AfterInsert nuevamente

// ✅ CORRECTO - Usar BeforeInsert para cambios
Trigger BeforeInsert
  Code
    &Estado = 'Completado'       // ← Cambiar ANTES de DB
```

### Error 2: Eliminación Recurrente en AfterDelete

```geneexus
// ❌ INCORRECTO - Riesgo de recursión infinita
Trigger AfterDelete
  Code
    &Padre = new Pedido()
    &Padre.Load(&PedidoId)
    &Padre.Delete()               // ← Activa AfterDelete del padre

// ✅ CORRECTO - Controlar recursión con flag
// (En GeneXus, evitar eliminar objetos padre desde AfterDelete de hijos)
Trigger AfterDelete
  Code
    // En lugar de eliminar padre, marcar para eliminación diferida
    Call 'MarcarPadreParaEliminación' receiving &PedidoId
```

### Error 3: Lógica Pesada en Triggers

```geneexus
// ❌ INCORRECTO - Bloquea la transacción
Trigger AfterInsert
  Code
    For each Cliente
      // Procesar todos los clientes en cada inserción
      // Degrada performance significativamente
    EndFor

// ✅ CORRECTO - Delegar a Procedure asíncrono
Trigger AfterInsert
  Code
    Call 'ProcesarActualizaciónBackground' receiving &Id
```

## Referencias
- Consultar `genexus-eventos.md` para más detalles sobre eventos
- Consultar `genexus-best-practices.md` para patrones recomendados

## WWP Generated Block

WorkWithPlus (DVelop) delimits generated code with:
- `/* Generated by DVelop Work With Plus Pattern [Start] - Do not change */`
- `/* Generated by DVelop Work With Plus Pattern [End] - Do not change */`

RULE: Never modify/delete code between `/* Generated by DVelop Work With Plus Pattern [Start] - Do not change */` and `/* Generated by DVelop Work With Plus Pattern [End] - Do not change */`.
Custom code must go BEFORE `/* Generated by DVelop Work With Plus Pattern [Start] - Do not change */` or AFTER `/* Generated by DVelop Work With Plus Pattern [End] - Do not change */` only.

