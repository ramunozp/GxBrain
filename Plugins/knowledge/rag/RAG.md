---
name: genexus-objetos
description: Guía completa de objetos GenExus (WebPanel, Transaction, Procedure, WebComponent) con patrones, mejores prácticas y ejemplos de implementación
license: MIT
compatibility: opencode
metadata:
  audience: genexus-developers
  workflow: development
  domain: low-code
  version: "1.0"
---

# GenExus Objetos - Guía Completa

Este RAG proporciona conocimiento especializado sobre los cuatro objetos principales de GenExus: **WebPanel**, **Transaction**, **Procedure** y **WebComponent**. Incluye patrones de diseño, mejores prácticas, validaciones y ejemplos prácticos.

---

## Descripción General

GenExus es una plataforma low-code que utiliza objetos como abstracciones para la creación de aplicaciones. Los cuatro objetos más importantes son:

1. **WebPanel** - Interfaces de usuario web sin lógica de persistencia
2. **Transaction** - Objetos con CRUD completo y persistencia en BD
3. **Procedure** - Lógica de negocio reutilizable sin interfaz
4. **WebComponent** - Componentes UI reutilizables para embeber en otros objetos

---

## 1. WEBPANEL

### Definición
Un WebPanel es un objeto de presentación web que **NO persiste datos directamente en la base de datos**. Se utiliza para mostrar información, recopilar datos temporales o navegar entre pantallas.

### Estructura básica

```geneexus
WebPanel <nombre>
  Private Section
    Attributes
    Variables
  
  Events
    Start  // Se ejecuta al cargar la página
    Accept // Se ejecuta al presionar un botón de aceptación
    Cancel // Se ejecuta al presionar cancelar
  
  Rules
    // Validaciones y cálculos
  
  Web Form
    // Controles visuales (Edit, Button, Image, Table, etc)
```

### Características principales

| Característica | Descripción |
|----------------|------------|
| **Persistencia** | No persiste en BD (a menos que sea manual) |
| **Interfaz** | Solo web (no hay versión escritorio) |
| **Parámetros** | Puede recibir parámetros de entrada |
| **Reutilización** | Puede llamar a Procedures o ser llamado desde otros objetos |
| **Eventos** | Start, Accept, Cancel, más eventos personalizados |
| **Controles** | Edit, Button, Image, Table, Grid, etc. |

### Mejores prácticas

**✓ DO:**
- Usar para dashboards, reportes, búsquedas
- Separar lógica de presentación mediante Procedures
- Validar entrada del usuario
- Usar Web Components para UI reutilizable
- Implementar paginación en tablas grandes

**✗ DON'T:**
- Insertar lógica compleja directamente en WebPanel
- Queries directas a BD sin abstracción
- WebPanels sin validación
- Pasar demasiados parámetros (máx 5-7)

### Ejemplo 1: WebPanel simple de búsqueda

```geneexus
WebPanel ClienteSearch
  Private Section
    Attributes
      clienteId *
      clienteNombre
      clienteEmail
    
    Variables
      v_resultados (Collection of ClienteDto)
  
  Events
    Start
      &v_resultados = new()
    
    Search
      Call 'BuscarClientes' receiving 
        &clienteNombre returning &v_resultados
  
  Rules
    Rule 'ValidarBusqueda'
      When strlen(&clienteNombre) < 3
        msg = 'Ingrese al menos 3 caracteres'
  
  Web Form
    Table &v_resultados
      Column clienteNombre
      Column clienteEmail
      Click → Call 'VerDetalle' with &clienteId
```

### Ejemplo 2: WebPanel con formulario y validaciones

```geneexus
WebPanel ContatoForm
  Private Section
    Attributes
      nombre
      email
      telefono
      mensaje
    
    Variables
      v_contactoEnviado (Boolean)
  
  Events
    Start
      &v_contactoEnviado = false
    
    Accept
      If &v_contactoEnviado = false
        Call 'EnviarContacto' receiving 
          &nombre, &email, &telefono, &mensaje
        &v_contactoEnviado = true
        msg = 'Contacto enviado exitosamente'
      EndIf
  
  Rules
    Rule 'ValidarEmail'
      When not (&email like '%@%')
        msg = 'Email inválido'
    
    Rule 'ValidarTelefono'
      When strlen(&telefono) < 10
        msg = 'Teléfono incompleto'
  
  Web Form
    Edit nombre 'Nombre' size=40
    Edit email 'Email' size=40
    Edit telefono 'Teléfono' size=20
    Edit mensaje 'Mensaje' multiline size=80
    Button Accept 'Enviar'
```

### Entrada (Parámetros para WebPanel)

Los WebPanels reciben parámetros de entrada que son **definidos explícitamente**:

```geneexus
WebPanel ProductoDetalle(
  in:pProductoId *,
  in:pMostrarHistorico Boolean = false
)
  // El objeto recibe estos parámetros desde el llamador
```

### Salida (Resultado de WebPanel)

Los WebPanels devuelven datos mediante:
- Atributos que se muestran en la interfaz
- Llamadas a eventos del cliente web
- Navegación a otros objetos
- Retorno de valores

---

## 2. TRANSACTION

### Definición
Una Transaction es un objeto que implementa **CRUD completo** (Create, Read, Update, Delete) con **persistencia automática en la base de datos**. Es la abstracción principal de GenExus para manipular datos.

### Estructura básica

```geneexus
Transaction <nombre>
  // Llave primaria (obligatoria)
  Id *
  
  // Atributos
  Nombre
  Email
  Teléfono
  FechaCreación
  Estado
  
  // Índices para búsquedas eficientes
  Index idx_nombre (Nombre)
  Index idx_email (Email)
  
  // Triggers
  Trigger BeforeInsert
  Trigger AfterInsert
  Trigger BeforeUpdate
  Trigger AfterUpdate
  Trigger BeforeDelete
  Trigger AfterDelete
  
  // Reglas de negocio
  Rules
    Rule 'ValidarEmail'
    Rule 'ValidarEstado'
  
  // Eventos disponibles solo en interfaz
  Events
    Accept  // Guardar
    Cancel  // Cancelar
```

### Características principales

| Característica | Descripción |
|----------------|------------|
| **Persistencia** | **Automática** en BD (no requiere código explícito de INSERT/UPDATE/DELETE) |
| **CRUD** | Implementa Create, Read, Update, Delete automáticamente |
| **Llave primaria** | Obligatoria, marcada con asterisco (*) |
| **Interfaz** | Web y Desktop (si el generador lo soporta) |
| **Triggers** | Before/After Insert, Update, Delete |
| **Validaciones** | Rules ejecutadas antes de persistir |
| **Índices** | Para optimizar búsquedas |

### Ciclo de vida de una Transaction

```
1. START (Se abre la pantalla)
   ↓
2. LOAD (Se cargan datos si es UPDATE)
   ↓
3. USER EDITS (Usuario modifica campos)
   ↓
4. RULES (Se ejecutan las Rules de validación)
   ↓
5. TRIGGERS BeforeInsert/BeforeUpdate (Lógica antes de guardar)
   ↓
6. DATABASE PERSIST (Se guarda automáticamente)
   ↓
7. TRIGGERS AfterInsert/AfterUpdate (Lógica después de guardar)
   ↓
8. ACCEPT/CANCEL (Cierra la pantalla)
```

### Mejores prácticas

**✓ DO:**
- Usar para entidades principales (Clientes, Productos, Pedidos)
- Implementar validaciones mediante Rules
- Usar Triggers para lógica post-actualización
- Crear índices para campos frecuentemente buscados
- Separar lógica compleja en Procedures llamados desde Transactions

**✗ DON'T:**
- Insertar lógica muy compleja en Triggers
- Transactions sin validaciones
- Modificar llaves primarias
- Ignorar el índice por defecto (llama a ser creado automáticamente)

### Ejemplo 1: Transaction básica - Cliente

```geneexus
Transaction Cliente
  Id *
  Nombre
  Email
  Teléfono
  Estado (Values: Activo, Inactivo, Suspendido)
  FechaCreación
  FechaÚltimaModificación
  
  Index idx_nombre (Nombre)
  Index idx_email (Email)
  
  Trigger BeforeInsert
    &FechaCreación = now()
    &FechaÚltimaModificación = now()
    &Estado = 'Activo'
  
  Trigger BeforeUpdate
    &FechaÚltimaModificación = now()
  
  Rules
    Rule 'ValidarEmail'
      When strlen(&Email) < 5 or not (&Email like '%@%')
        msg = 'Email inválido'
        stop
    
    Rule 'ValidarNombre'
      When strlen(&Nombre) < 3
        msg = 'Nombre debe tener al menos 3 caracteres'
        stop
    
    Rule 'ValidarTelefono'
      When strlen(&Teléfono) > 0 and strlen(&Teléfono) < 10
        msg = 'Teléfono incompleto'
```

### Ejemplo 2: Transaction con relaciones - Pedido

```geneexus
Transaction Pedido
  Id *
  ClienteId * // FK referencing Cliente
  FechaPedido
  FechaEntrega
  TotalMonto
  Estado (Values: Pendiente, Confirmado, Enviado, Entregado, Cancelado)
  
  // Referencia a la transaction Cliente
  Reference ClienteId Cliente.Id
  
  Trigger BeforeInsert
    &FechaPedido = now()
    &Estado = 'Pendiente'
  
  Trigger AfterInsert
    // Actualizar contador de pedidos del cliente
    Call 'ActualizarEstadísticasCliente' receiving &ClienteId
  
  Rules
    Rule 'ValidarFechas'
      When &FechaEntrega < &FechaPedido
        msg = 'Fecha entrega debe ser posterior a fecha pedido'
        stop
    
    Rule 'ValidarMonto'
      When &TotalMonto <= 0
        msg = 'Monto debe ser positivo'
        stop
```

### Entrada (Parámetros)

Las Transactions pueden recibir parámetros iniciales:

```geneexus
Transaction Producto(in:pProductoId *)
  // Se carga automáticamente el producto con esa ID
```

### Salida (Persistencia automática)

Cuando el usuario presiona Accept, GenExus:
1. Valida todas las Rules
2. Ejecuta Trigger BeforeInsert/Update
3. **Persiste automáticamente en BD**
4. Ejecuta Trigger AfterInsert/Update

---

## 3. PROCEDURE

### Definición
Un Procedure es un **objeto sin interfaz** que contiene **lógica reutilizable** que puede ser llamada desde cualquier otro objeto. No tiene persistencia automática ni interfaz visual.

### Estructura básica

```geneexus
Procedure <nombre>
  // Parámetros de entrada
  Private Section
    Parm in:pParametro1 *
    Parm in:pParametro2
    Parm out:oResultado
    Parm inout:ioContador
    
    // Variables locales
    Variables
      v_temp
      v_contador
  
  // Cuerpo del Procedure
  Code
    For each record in tabla
      // Lógica
    EndFor
    
    // Retornar resultados
    &oResultado = v_temp
```

### Características principales

| Característica | Descripción |
|----------------|------------|
| **Interfaz** | No tiene (es lógica pura) |
| **Llamada** | Desde WebPanel, Transaction, otro Procedure |
| **Parámetros** | in (entrada), out (salida), inout (entrada/salida) |
| **Retorno** | Solo mediante parámetros out/inout |
| **Reutilización** | Alta - puede ser llamado desde múltiples lugares |
| **Testing** | Fácil de testear por ser aislado |

### Tipos de Procedures

**1. Procedure de validación**
```geneexus
Procedure ValidarCliente
  Parm in:pClienteId *
  Parm out:oEsValido Boolean
  Parm out:oMensajeError
  
  Code
    &oEsValido = true
    If pClienteId is null
      &oEsValido = false
      &oMensajeError = 'ClienteId es requerido'
    EndIf
```

**2. Procedure de cálculo**
```geneexus
Procedure CalcularMontoFinal
  Parm in:pMontoBase Numeric
  Parm in:pImpuesto Numeric
  Parm in:pDescuento Numeric default 0
  Parm out:oMontoFinal Numeric
  
  Code
    &oMontoFinal = &pMontoBase * (1 + &pImpuesto) - &pDescuento
```

**3. Procedure de integración/API**
```geneexus
Procedure ConsultarAPIExterna
  Parm in:pEndpoint
  Parm in:pApiKey
  Parm out:oRespuesta
  Parm out:oError Boolean
  
  Code
    // Llamar API externa
    // Procesar respuesta
    // Retornar resultado
```

**4. Procedure de reporting**
```geneexus
Procedure GenerarReporteVentas
  Parm in:pFechaInicio
  Parm in:pFechaFin
  Parm in:pRegión
  Parm out:oReporte (Collection of ReporteDto)
  
  Code
    For each Venta where fecha >= &pFechaInicio 
                     and fecha <= &pFechaFin
                     and región = &pRegión
      // Agregar a colección
    EndFor
```

### Mejores prácticas

**✓ DO:**
- Mantener Procedures con responsabilidad única
- Usar nombres descriptivos que comienzan con verbo (Calcular, Validar, Generar)
- Parámetros claramente documentados
- Validar parámetros de entrada
- Usar colecciones para retornar múltiples resultados

**✗ DON'T:**
- Procedures con lógica extremadamente compleja
- Parámetros sin tipo definido
- Procedures con demasiados parámetros (máx 5-7)
- Ignorar errores en integraciones

### Ejemplo completo: Procedure de validación de email

```geneexus
Procedure ValidarEmail
  Parm in:pEmail
  Parm out:oEsValido Boolean
  Parm out:oMensajeError
  
  Private Section
    Variables
      v_dominios (Collection)
      v_dominioValido Boolean
  
  Code
    &oEsValido = true
    &oMensajeError = ''
    
    // Validar formato básico
    If pEmail is null or strlen(&pEmail) = 0
      &oEsValido = false
      &oMensajeError = 'Email no puede estar vacío'
      Return
    EndIf
    
    If not (&pEmail like '%@%.%')
      &oEsValido = false
      &oMensajeError = 'Formato de email inválido'
      Return
    EndIf
    
    // Validar que no exista en BD
    If There is Cliente where Email = &pEmail
      &oEsValido = false
      &oMensajeError = 'Email ya está registrado'
      Return
    EndIf
    
    // Si llegó aquí, es válido
    &oEsValido = true
```

---

## 4. WEBCOMPONENT

### Definición
Un WebComponent es una **abstracción reutilizable** que contiene tanto interfaz visual como lógica asociada. Se embebe dentro de WebPanels o Transactions para promover reutilización de código.

### Estructura básica

```geneexus
WebComponent <nombre>
  // Parámetros de entrada
  Parm in:pDato1
  Parm in:pDato2
  
  Private Section
    Attributes
      interno1
      interno2
    
    Variables
      v_aux
  
  Events
    Start
    OnDataChange
    OnClick
  
  Rules
    Rule 'Validación'
  
  Web Form
    // Controles visuales
```

### Características principales

| Característica | Descripción |
|----------------|------------|
| **Reutilización** | Se embebe en múltiples WebPanels/Transactions |
| **Encapsulación** | Tiene su propia lógica y estado |
| **Interfaz** | Visual web |
| **Comunicación** | Parámetros de entrada, eventos de salida |
| **Persistencia** | No (a menos que lo maneje explícitamente) |
| **Invocación** | Automática por GenExus cuando se embebe |

### Ciclo de vida de un WebComponent

```
1. COMPONENT CREATED (Se embebe en el padre)
   ↓
2. START EVENT (Se inicializa)
   ↓
3. PARAMETERS SET (Se asignan parámetros in)
   ↓
4. USER INTERACTION (Usuario interactúa)
   ↓
5. EVENTS TRIGGERED (Se disparan eventos del componente)
   ↓
6. COMPONENT NOTIFIED (El padre recibe notificaciones)
```

### Mejores prácticas

**✓ DO:**
- WebComponents pequeños y enfocados (datepicker, selector, filtros)
- Parámetros de entrada claramente definidos
- Documentar eventos de salida
- Usar para UI que se repite en múltiples pantallas
- Mantener estado mínimo

**✗ DON'T:**
- WebComponents con lógica muy compleja
- WebComponents que persisten datos directamente
- Parámetros sin documentación
- Múltiples responsabilidades en un solo WebComponent

### Ejemplo 1: WebComponent simple - DatePicker

```geneexus
WebComponent DatePickerCustom
  Parm in:pFechaInicial (Date)
  Parm in:pFechaMinima (Date) optional
  Parm in:pFechaMaxima (Date) optional
  Parm out:oFechaSeleccionada (Date)
  
  Private Section
    Attributes
      fechaSeleccionada (Date)
    
    Variables
      v_hoy (Date)
  
  Events
    Start
      &v_hoy = today()
      &fechaSeleccionada = &pFechaInicial
    
    OnDateChange
      // Validar rango
      If &pFechaMinima is not null and 
         &fechaSeleccionada < &pFechaMinima
        msg = 'Fecha anterior a la mínima permitida'
      EndIf
      
      If &pFechaMaxima is not null and 
         &fechaSeleccionada > &pFechaMaxima
        msg = 'Fecha posterior a la máxima permitida'
      EndIf
      
      &oFechaSeleccionada = &fechaSeleccionada
  
  Web Form
    Edit fechaSeleccionada 'Seleccionar fecha' 
      type=Date 
      min=&pFechaMinima 
      max=&pFechaMaxima
```

### Ejemplo 2: WebComponent complejo - Filtros

```geneexus
WebComponent FiltrosBúsqueda
  Parm in:pRegiones (Collection of Region)
  Parm in:pEstados (Collection of Estado)
  Parm out:oRegiónSeleccionada
  Parm out:oEstadoSeleccionado
  Parm out:oFechaDesde (Date)
  Parm out:oFechaHasta (Date)
  
  Private Section
    Attributes
      regiónSeleccionada
      estadoSeleccionado
      fechaDesde (Date)
      fechaHasta (Date)
    
    Variables
      v_esValido Boolean
  
  Events
    Start
      &regiónSeleccionada = ''
      &estadoSeleccionado = ''
      &fechaDesde = addmonths(today(), -1)
      &fechaHasta = today()
    
    OnFiltroChange
      Call 'ValidarFiltros'
      If &v_esValido
        // Notificar al padre que cambió
        &oRegiónSeleccionada = &regiónSeleccionada
        &oEstadoSeleccionado = &estadoSeleccionado
        &oFechaDesde = &fechaDesde
        &oFechaHasta = &fechaHasta
      EndIf
  
  Rules
    Rule 'ValidarFiltros'
      When &fechaHasta < &fechaDesde
        msg = 'Fecha hasta debe ser posterior a desde'
        &v_esValido = false
    
    Rule 'ValidarFiltros'
      When &regiónSeleccionada = '' and &estadoSeleccionado = ''
        msg = 'Seleccione al menos región o estado'
        &v_esValido = false
  
  Web Form
    Combo regiónSeleccionada 'Región' 
      Source(&pRegiones)
    
    Combo estadoSeleccionado 'Estado' 
      Source(&pEstados)
    
    Edit fechaDesde 'Desde' type=Date
    Edit fechaHasta 'Hasta' type=Date
    
    Button 'Aplicar' Event=OnFiltroChange
```

### Cómo embeber un WebComponent

Dentro de un WebPanel o Transaction:

```geneexus
WebPanel ClienteSearch
  Private Section
    Variables
      v_región
      v_estado
  
  Events
    Start
      // Inicializar
  
  Web Form
    // Embeber el WebComponent
    WebComponent FiltrosBúsqueda
      Parameter &pRegiones = GetRegiones()
      Parameter &pEstados = GetEstados()
      Returning &v_región, &v_estado
    
    // El resto de la interfaz
```

---

## Comparativa de Objetos

| Aspecto | WebPanel | Transaction | Procedure | WebComponent |
|---------|----------|-------------|-----------|--------------|
| **Interfaz** | Sí | Sí | No | Sí |
| **Persistencia** | No (manual) | **Automática** | No | No |
| **CRUD** | Manual | **Automático** | No | No |
| **Reutilización** | Media | Baja | **Alta** | **Muy alta** |
| **Lógica** | Presentación | Datos + Presentación | Lógica pura | Presentación |
| **Validaciones** | Rules/Code | Rules + Triggers | Code | Rules/Code |
| **Llamable desde** | Otros objetos | Reportes | Cualquier objeto | WebPanel/Transaction |

---

## Patrones comunes

### Patrón 1: Layered Architecture (Recomendado)

```
WebPanel/Transaction (Presentación)
        ↓
    Procedure (Lógica)
        ↓
    Database
```

**Ejemplo:**
```geneexus
WebPanel BuscarClientes
  Events
    Search
      Call 'BuscarClientesProcedure' receiving 
        &nombre returning &resultados

Procedure BuscarClientesProcedure
  Parm in:pNombre
  Parm out:oResultados (Collection)
  
  Code
    For each Cliente where nombre like &pNombre
      // Procesar
    EndFor
```

### Patrón 2: WebComponent reutilizable

```
WebPanel 1  ─┐
            ├─→ WebComponent Personalizado
WebPanel 2  ─┘
```

### Patrón 3: Transaction con Procedures de negocio

```
Transaction Cliente
    ├─ Trigger → Call 'ValidarCliente'
    ├─ Rule → Call 'VerificarEmail'
    └─ Accept → Call 'LoguearAcción'
```

---

## Validaciones comunes

### Para todos los objetos

```geneexus
Rule 'ValidarRequerido'
  When &campo is null or strlen(&campo) = 0
    msg = 'Este campo es requerido'

Rule 'ValidarLongitud'
  When strlen(&campo) > 100
    msg = 'Máximo 100 caracteres'

Rule 'ValidarRango'
  When &número < 0 or &número > 1000
    msg = 'Debe estar entre 0 y 1000'
```

### Validaciones de BD

```geneexus
Rule 'VerificarExistencia'
  When There is Cliente where Id = &clienteId
    msg = 'Cliente ya existe'

Rule 'VerificarReferencia'
  When not There is Cliente where Id = &clienteIdFk
    msg = 'Cliente no existe'
```

---

## Referencias y recursos

Documentación relacionada en el knowledge base:
- `structure/syntax.md` - Sintaxis y palabras clave
- `skill/genexus-triggers.md` - Triggers disponibles por objeto
- `skill/genexus-events.md` - Eventos y ciclos de vida
- `skill/genexus-webpanel.md` - Controles web disponibles
- `skill/genexus-best-practices.md` - Mejores prácticas detalladas



---

## Entrada esperada (Cómo usar este RAG)

El agente debe activarse cuando:
- Se necesita crear un WebPanel, Transaction, Procedure o WebComponent
- Se requiere explicar diferencias entre objetos
- Se necesita ayuda con validaciones o triggers
- Se busca refactorizar código siguiendo patrones
- Se necesitan ejemplos de implementación

**Ejemplos de triggers:**
- "Crea un WebPanel que..."
- "¿Cómo hago una Transaction para..."
- "Necesito un Procedure que valide..."
- "Quiero un WebComponent reutilizable..."
- "¿Cuál es la diferencia entre WebPanel y Transaction?"

---

## Salida esperada

Proporcionar:
1. Estructura clara del objeto
2. Ejemplo de código GenExus
3. Validaciones necesarias
4. Mejores prácticas específicas
5. Posibles errores comunes
6. Referencias a documentación adicional

---

## Versión
- **1.0** - Inicial (2025-05-09)
- Objetos: WebPanel, Transaction, Procedure, WebComponent
- Ejemplos incluidos: 6 (2 por objeto principal)
- Patrones: 3

---

## Apéndice: Fórmulas de Agregación y Filtros Implícitos

## Requisito Crítico: Filtros Implícitos por Primary Key

### ⚠️ COMPORTAMIENTO CLAVE

Si la **tabla base de una fórmula de agregación** (Sum, Count, Max, Min, Find, Avg) **coincide con la tabla del For Each**, GeneXus aplica un **filtro implícito automático por Primary Key**.

#### Problema: Filtro Implícito No Deseado


// Entity: EntityRecord (tabla base)
// Scenario: Agregar totales por grupo

For Each
    Where EntityRecord.Status = "Active"
    Order EntityRecord.Category

    &TotalAmount = Sum(EntityRecord.Amount)
    // ❌ INCORRECTO: Filtra por Primary Key dentro del loop
    // Resultado: Solo suma el Amount del registro actual, no del grupo

    Print EntityRecord.Category, &TotalAmount
End For


**Resultado Incorrecto**:

Category A | 100.00  (solo ese registro)
Category B | 50.00   (solo ese registro)


---

## Solución 1: Usar Cláusula "Unique"

La cláusula `Unique` rompe el filtro implícito y agrupa correctamente:


// ✅ CORRECTO: Unique agrupa sin filtro implícito por Primary Key

For Each
    Where EntityRecord.Status = "Active"
    Order EntityRecord.Category
    Unique EntityRecord.Category  // ← Rompe el filtro implícito

    &TotalAmount = Sum(EntityRecord.Amount)
    // Ahora suma TODOS los registros de cada categoría

    Print EntityRecord.Category, &TotalAmount
End For


**Resultado Correcto**:

Category A | 500.00  (suma de todos los registros A)
Category B | 300.00  (suma de todos los registros B)


---

## Solución 2: Ejecutar Fórmula Fuera del Loop

Ejecutar la agregación **antes o después del For Each** elimina el filtro implícito:


// ✅ CORRECTO: Fórmula fuera del For Each

&TotalAmount = Sum(EntityRecord.Amount)
// Sin For Each activo, suma TODOS los registros

For Each
    Where EntityRecord.Status = "Active"
    Order EntityRecord.Category

    Print EntityRecord.Category, &TotalAmount
End For


**Ventaja**: Accede a la BD directamente sin filtro implícito.

---

## Fórmulas de Agregación en GeneXus

### Sum() - Sumar valores


// Suma todos los Amount donde Status es "Active"
&TotalSales = Sum(EntityRecord.Amount,
                  EntityRecord.Status = "Active")

// Syntax alternativa con filtro in-place
For Each
    Where EntityRecord.Status = "Active"
    Unique EntityRecord.Department

    &DeptTotal = Sum(EntityRecord.Amount,
                     EntityRecord.Department = &Department)
    Print &Department, &DeptTotal
End For


### Count() - Contar registros


// Contar registros activos
&ActiveCount = Count(EntityRecord,
                     EntityRecord.Status = "Active")

// Con Unique para contar por grupo
For Each
    Where EntityRecord.Status = "Active"
    Order EntityRecord.Region
    Unique EntityRecord.Region

    &RegionCount = Count(EntityRecord,
                         EntityRecord.Region = &Region)
    Print &Region, &RegionCount
End For


### Avg() - Promedio


// Promedio de Amount para registros activos
&AvgAmount = Avg(EntityRecord.Amount,
                 EntityRecord.Status = "Active")

// Con agrupamiento
For Each
    Unique EntityRecord.Category

    &CategoryAvg = Avg(EntityRecord.Amount,
                       EntityRecord.Category = &Category)
    Print &Category, &CategoryAvg
End For


### Max() y Min() - Máximo y Mínimo


// Máximo Amount
&MaxAmount = Max(EntityRecord.Amount,
                 EntityRecord.Status = "Active")

// Mínimo Amount
&MinAmount = Min(EntityRecord.Amount,
                 EntityRecord.Status = "Active")

// Con múltiples condiciones
For Each
    Unique EntityRecord.Product

    &ProductMax = Max(EntityRecord.Price,
                      EntityRecord.Product = &Product AND
                      EntityRecord.EffectiveDate <= &Today)
    Print &Product, &ProductMax
End For


### Find() - Buscar primer valor


// Buscar el primer Amount para Status = "Pending"
&FirstPendingAmount = Find(EntityRecord.Amount,
                           EntityRecord.Status = "Pending")

// Con orden especificado
&HighestPriority = Find(EntityRecord.Priority,
                        EntityRecord.Status = "Pending",
                        Order EntityRecord.Priority Desc)


---

## Contexto de Ejecución de Fórmulas

### Ambiente 1: Dentro de For Each (Riesgo de Filtro Implícito)


For Each
    Where EntityRecord.Status = "Active"
    Order EntityRecord.Category

    // ⚠️ Fórmula dentro del loop - filtro implícito activo
    &Sum1 = Sum(EntityRecord.Amount)
    // Filtra por Primary Key del registro actual

    // ✅ Usar Unique para romper filtro
    &Sum2 = Sum(EntityRecord.Amount,
                EntityRecord.Category = &Category)

    Print &Category, &Sum1, &Sum2
End For


### Ambiente 2: Fuera de For Each (Sin Filtro Implícito)


// ✅ Seguro: Ejecución directa sin For Each
&TotalAll = Sum(EntityRecord.Amount)
&CountAll = Count(EntityRecord, EntityRecord.Status = "Active")
&AvgAll = Avg(EntityRecord.Amount)

For Each
    Where EntityRecord.Status = "Active"
    Order EntityRecord.Category

    Print &Category, &TotalAll, &CountAll, &AvgAll
End For


---

## Transformaciones de Datos en Agregaciones

### Aplicar Operaciones Matemáticas


// Sumar con multiplicación implícita
&RevenueTotal = Sum(EntityRecord.Amount * EntityRecord.Quantity,
                    EntityRecord.Status = "Shipped")

// Promedio de valores transformados
&AvgPrice = Avg(EntityRecord.UnitPrice / EntityRecord.Discount,
                EntityRecord.EffectiveDate >= &StartDate)

// Máximo de valor calculado
&MaxDiscount = Max(EntityRecord.Price * 0.15,
                   EntityRecord.Category = "Premium")


### Filtros Complejos con múltiples Condiciones


// AND múltiple
&Count1 = Count(EntityRecord,
                EntityRecord.Status = "Active" AND
                EntityRecord.Amount > 1000 AND
                EntityRecord.Category IN ("A", "B", "C"))

// OR múltiple
&Sum2 = Sum(EntityRecord.Amount,
            EntityRecord.Status = "Pending" OR
            EntityRecord.Status = "InProgress")

// Combinación AND/OR
&Avg3 = Avg(EntityRecord.Amount,
            (EntityRecord.Status = "Active" OR
             EntityRecord.Status = "InProgress") AND
            EntityRecord.Amount >= 100)


---

## Anidación de Fórmulas (Máximo 1 Nivel)

### ✅ CORRECTO - 1 Nivel de Anidación


// Nivel 1: Sum dentro de un valor
&MaxSum = Max(Sum(EntityRecord.Amount),
              EntityRecord.Category)
// ✅ Permitido: Solo 1 nivel de profundidad


### ❌ INCORRECTO - 2+ Niveles de Anidación


// Nivel 1 → Nivel 2 → Nivel 3 (ERROR)
&Result = Sum(Max(Count(EntityRecord, ...), ...), ...)
// ❌ No permitido: Excede 1 nivel de anidación
// Error: "The formula cannot be nested more than 1 level"


### Alternativa para Múltiples Niveles


// Usar variables intermedias para simular múltiples niveles

// Paso 1: Primera agregación
&Temp1 = Count(EntityRecord, EntityRecord.Status = "Active")

// Paso 2: Segunda agregación usando resultado anterior
&Temp2 = Max(EntityRecord.Amount,
             EntityRecord.Count > &Temp1)

// Paso 3: Resultado final
&FinalResult = Sum(EntityRecord.Amount,
                   EntityRecord.Status = "Active")


---

## Performance: Optimización de Fórmulas

### Uso de Índices


// ✅ RÁPIDO: Columna indexada en filtro
&Sum1 = Sum(EntityRecord.Amount,
            EntityRecord.Status = "Active")  // Status está indexado

// ❌ LENTO: Columna no indexada en filtro
&Sum2 = Sum(EntityRecord.Amount,
            EntityRecord.InternalNotes = "special")  // No indexado


### Reducir Alcance de Datos


// ❌ Procesar TODO
&TotalLarge = Sum(EntityRecord.Amount)  // Miliones de registros

// ✅ Filtrar primero
&TotalFiltered = Sum(EntityRecord.Amount,
                     EntityRecord.CreatedDate >= &StartDate AND
                     EntityRecord.Status = "Active")  // Menos registros


---

## Casos de Uso Prácticos

### Caso 1: Reporte por Departamento con Totales


// DataProvider para reporte
For Each
    Where Salary.Department <> ""
    Order Salary.Department
    Unique Salary.Department

    &DeptName = Salary.Department
    &DeptTotal = Sum(Salary.Amount,
                     Salary.Department = &DeptName)
    &DeptAvg = Avg(Salary.Amount,
                   Salary.Department = &DeptName)
    &DeptCount = Count(Salary,
                       Salary.Department = &DeptName)

    &Record.DeptName = &DeptName
    &Record.Total = &DeptTotal
    &Record.Average = &DeptAvg
    &Record.Count = &DeptCount

    Insert Into &Collection
End For


### Caso 2: Validación de Límites en Triggers


// Before Insert/Update trigger
Rules
    &MaxLimit = 5000
    &CurrentSum = Sum(EntityRecord.Amount,
                      EntityRecord.Month = &Month)

    If &CurrentSum + EntityRecord.Amount > &MaxLimit
        &ValidationError = "Límite mensual excedido"
        This.ValidationMessages.AddError(&ValidationError)
    End If
End Rules


### Caso 3: Dashboard con Agregaciones


// Procedure para cálculos de dashboard
Sub GetDashboardMetrics()
    &TotalRevenue = Sum(Transact.Amount,
                        Transact.Status = "Completed")
    &AverageOrder = Avg(Transact.Amount,
                        Transact.Type = "Order")
    &MaxTransaction = Max(Transact.Amount)
    &ActiveCustomers = Count(Customer,
                             Customer.Status = "Active")

    &Dto.TotalRevenue = &TotalRevenue
    &Dto.AverageOrder = &AverageOrder
    &Dto.MaxTransaction = &MaxTransaction
    &Dto.ActiveCustomers = &ActiveCustomers

    &Result.Value = &Dto.ToJson()
    &Result.Success = True
End Sub


---

**Válido para**: GeneXus 18 U14+  
**Densidad**: 80% código, 20% explicación  
**Complejidad**: Intermedio - Avanzado
