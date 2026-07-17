<!-- creado por RAMP -->
# Business Component (BC) en GeneXus: Fundamentos Teóricos

## ¿Qué es un Business Component?

Un Business Component (BC) es una forma de exponer una Transaction como una API programática, permitiendo crear, leer, actualizar y eliminar registros desde código GeneXus con validaciones y triggers incluidos. Representa una capa de abstracción que encapsula la lógica de acceso a datos y las reglas de negocio asociadas a una entidad.

## Principios Fundamentales

### Encapsulamiento de Lógica de Negocio

Los BC encapsulan tanto el acceso a datos como las reglas de negocio asociadas a una entidad específica. Esto significa que:
- Toda la lógica de creación, lectura, actualización y eliminación está centralizada
- Las validaciones (Rules) se ejecutan automáticamente
- Los triggers se disparan automáticamente en los puntos apropiados del ciclo de vida
- El consumidor del BC no necesita conocer los detalles de la implementación de datos

### Abstracción de la Persistencia

Un BC proporciona una interfaz de alto nivel para interactuar con los datos que oculta los detalles de la persistencia subyacente:
- No es necesario escribir SQL explícito para operaciones básicas
- El mapeo objeto-relacional es manejado automáticamente por GeneXus
- Los cambios en el esquema de la base de datos pueden ser absorbidos por el BC sin afectar a sus consumidores (en muchos casos)

## Ciclo de Vida de un Business Component

El ciclo de vida típico de un BC involucra varias etapas:

1. **Instanciación**: Crear una nueva instancia del BC usando el operador `new()`
2. **Carga (opcional)**: Poblar la instancia con datos existentes de la base de datos usando el método `Load()`
3. **Modificación**: Establecer o modificar los valores de los atributos del BC
4. **Validación**: Ejecutar automáticamente las Rules definidas en la Transaction
5. **Ejecución de Triggers**: Disparar los triggers apropiados (BeforeInsert/BeforeUpdate, etc.)
6. **Persistencia**: Ejecutar la operación física en la base de datos (INSERT/UPDATE/DELETE)
7. **Ejecución de Triggers Posteriores**: Disparar los triggers AfterInsert/AfterUpdate/AfterDelete
8. **Verificación del Resultado**: Comprobar el éxito o fracaso de la operación usando métodos como `Success()`, `Failed()`, `GetErrors()`

## Métodos Principales

### Load

El método `Load()` se utiliza para poblar una instancia de BC con datos existentes:
- Puede cargar por clave primaria
- Puede cargar con condiciones adicionales
- Devuelve un valor booleano indicando si la carga fue exitosa

### Save

El método `Save()` ejecuta la operación de persistencia:
- Determina automáticamente si debe realizar un INSERT o UPDATE basado en si la instancia está cargada
- Ejecuta el pipeline completo: Rules → Triggers Before → Operación DB → Triggers After
- Devuelve un valor booleano indicando el éxito de la operación

### Delete

El método `Delete()` elimina la instancia de la base de datos:
- Sólo funciona si la instancia está cargada (tiene datos de la base de datos)
- Ejecuta el pipeline de eliminación: Rules → Triggers Before → Operación DB → Triggers After

## Propiedades y Métodos de Estado

Los BC proporcionan varias propiedades para inspeccionar su estado:

- `IsEmpty()`: Verdadero si la instancia no ha sido cargada ni tiene datos asignados
- `Loaded`: Verdadero si la instancia fue cargada exitosamente desde la base de datos
- `Success()`: Verdadero si la última operación (Save, Delete) fue exitosa
- `Failed()`: Verdadero si la última operación falló
- `GetErrors()`: Retorna una colección de errores si la última operación falló
- `GetMessages()`: Retorna mensajes informativos
- `GetWarnings()`: Retorna advertencias

## Transacciones y Unidad de Trabajo

Los BC operan dentro del contexto de una Unidad de Trabajo (LUW) de GeneXus:
- Las operaciones en un BC forman parte de una transacción de base de datos más amplia
- Es necesario ejecutar explícitamente `Commit` después de una operación exitosa para hacer los cambios permanentes
- En caso de error, se debe ejecutar `Rollback` para deshacer los cambios
- Esta explícita administración de transacciones proporciona control fino sobre cuándo se persisten los cambios

## Relación con Otros Conceptos GeneXus

Los BC se integran con varios componentes de la plataforma GeneXus:

- **Transactions**: Un BC **no es un tipo de objeto independiente** — es una Transaction existente con la propiedad `Business Component = True` habilitada. No se crea un "BC nuevo"; se habilita la propiedad BC sobre una Transaction ya existente con estructura y atributos válidos.
- **Rules**: Las reglas de validación definidas en la Transaction se ejecutan automáticamente al usar un BC
- **Triggers**: Los triggers Before/After Insert/Update/Delete se disparan automáticamente
- **Procedures**: Los BC se utilizan comúnmente dentro de Procedures para encapsular la lógica de acceso a datos
- **Servicios REST**: Los BC pueden ser expuestos como parámetros o retornados en servicios REST

Este conocimiento teórico proporciona la base necesaria para comprender y aplicar efectivamente las técnicas operativas detalladas en el skill correspondiente para usar Business Components en GeneXus.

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

