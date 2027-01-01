<!-- creado por RAMP -->
# Triggers en GeneXus: Fundamentos Teóricos

## ¿Qué son los Triggers?

Los triggers en GeneXus son bloques de código que se ejecutan automáticamente en puntos específicos del ciclo de vida de un objeto, particularmente en las Transactions. Representan un mecanismo para encapsular lógica que debe ejecutarse en momentos precisos relacionados con las operaciones de persistencia (INSERT, UPDATE, DELETE), sin requerir invocación explícita por parte del desarrollador.

> Corrección (verificada contra docs.genexus.com):
> sufijo `on <evento>;` en "Before Action Triggering events",
> https://docs.genexus.com/en/wiki?8283,Before+Action+Triggering+events ; lista de eventos
> del sistema en "Events in Transactions",
> https://docs.genexus.com/en/wiki?8042,Events+in+Transactions):
> Este documento usa la palabra "trigger" en sentido conceptual (el MOMENTO del ciclo de
> persistencia). En la sintaxis real de GeneXus NO existe un bloque `Trigger <Nombre>` ni un
> `Event AfterInsert` / `Event BeforeInsert`. `BeforeInsert`, `AfterInsert`, `BeforeUpdate`,
> `AfterUpdate`, `BeforeDelete`, `AfterDelete` son eventos de disparo que se agregan como
> sufijo `on <evento>;` al FINAL de una **Rule**. Ejemplo: `msg("Registro creado") on AfterInsert;`.
> Todo lo que sigue describe CUANDO se ejecuta cada disparador; para la SINTAXIS real ver
> `genexus-rules-rag.md`, seccion "Cuándo se dispara cada regla (Transaction)" (con URL en cada afirmación).
> El bloqueo se hace con `Error(...)`. `Default` no es un evento de disparo.
> Lista completa de valores de `on <evento>`: BeforeValidate, BeforeInsert, BeforeUpdate, BeforeDelete, BeforeComplete, AfterValidate, AfterInsert, AfterUpdate, AfterDelete, AfterComplete, AfterLevel `<nivel>` [Ref-Reglas].

## Paradigmas de Programación Reactiva

Los triggers representan una forma de programación reactiva dentro del contexto de GeneXus:
- **Reactividad**: El código se ejecuta en respuesta a eventos específicos (cambios en el estado de persistencia)
- **Desacoplamiento**: La lógica del trigger está separada de la lógica principal que inicia la operación
- **Ejecución automática**: No requiere llamada explícita; se dispara automáticamente cuando ocurre el evento asociado

Este enfoque contrasta con la programación imperativa tradicional donde el desarrollador debe especificar explícitamente cuándo y cómo ejecutar cada pieza de código.

## Ciclo de Vida de Persistencia en GeneXus

Para entender los triggers, es esencial comprender el ciclo completo que ocurre cuando se ejecuta una operación de persistencia en una Transaction:

### Pipeline de Operaciones de Persistencia

Cuando un usuario ejecuta una operación que resulta en un INSERT, UPDATE o DELETE en la base de datos (por ejemplo, presionando el botón de Accept en una Transaction), GeneXus sigue esta secuencia (modelo conceptual: la documentación describe el orden por dependencias de datos, no esta lista fija; el orden exacto no está verificado):

1. **Validación de Rules**: Ejecución de todas las Rules de validación definidas en la Transaction
   - Si cualquier Rule falla (usa `Error(...)`, que bloquea el guardado; ver genexus-rules-rag.md), el proceso se detiene aquí y se muestran los errores al usuario
   - Las Rules representan la capa de validación que debe pasar antes de cualquier operación de persistencia

2. **Ejecución de Triggers "Before"**: 
   - BeforeInsert (para operaciones de inserción)
   - BeforeUpdate (para operaciones de actualización)
   - BeforeDelete (para operaciones de eliminación)
   - Estos triggers se ejecutan ANTES de que ocurra la operación física en la base de datos
   - Si un trigger "Before" usa `Error(...)`, la operación se cancela y no se procede a la base de datos (no verificado: la documentación leída no lo describe para triggers Before)

3. **Operación Física en Base de Datos**:
   - El INSERT, UPDATE o DELETE real se ejecuta contra la base de datos
   - Esta es la operación de persistencia propiamente dicha

4. **Ejecución de Triggers "After"**:
   - AfterInsert (para operaciones de inserción)
   - AfterUpdate (para operaciones de actualización)
   - AfterDelete (para operaciones de eliminación)
   - Estos triggers se ejecutan DESPUÉS de que la operación física ha ocurrido en la base de datos
   - No pueden detener la operación (ya se ha persistido), pero pueden realizar lógica adicional basada en el resultado

### Propósito de la Separación

Esta separación en fases sirve a varios propósitos importantes:

- **Validación primero**: Las Rules validan los datos antes de hacer cualquier cambio costoso o antes de ejecutar lógica compleja en triggers
- **Lógica de preparación**: Los triggers "Before" pueden preparar datos, establecer valores por defecto, o realizar validaciones complejas que requieran acceso a otros datos
- **Operación atómica**: La operación física en BD ocurre en un punto bien definido, facilitando el razonamiento sobre la atomicidad y consistencia
- **Lógica de seguimiento**: Los triggers "After" pueden realizar lógica que depende de que la operación haya ocurrido exitosamente (por ejemplo, crear registros relacionados, enviar notificaciones, actualizar resúmenes)

## Tipos de Triggers y sus Propósitos Específicos

### Triggers de Insert

#### BeforeInsert
- **Propósito**: Preparar datos antes de insertar un nuevo registro
- **Casos de uso típicos**:
  - Establecer valores por defecto para campos (fechas de creación, usuarios que crearon, etc.). `Default` no es un evento; se evalúa por dependencias y solo en Insert (ver genexus-rules-rag.md)
  - Generar automáticamente valores únicos (códigos, números de secuencia)
  - Realizar validaciones que solo aplican a nuevas inserciones (por ejemplo, verificar que un código no exista)
  - Calcular campos derivados que dependen de otros valores
  - Establecer estados iniciales (por ejemplo, establecer estado = 'Activo' para nuevos registros)

#### AfterInsert
- **Propósito**: Realizar acciones que dependen de que el nuevo registro exista en la base de datos
- **Casos de uso típicos**:
  - Crear registros relacionados en otras tablas (por ejemplo, crear un registro de auditoría inicial)
  - Actualizar tablas de resúmenes o contadores (por ejemplo, incrementar contador de pedidos de un cliente)
  - Enviar notificaciones (correo electrónico, mensajes del sistema)
  - Iniciar procesos de trabajo en segundo plano
  - Registrar en tablas de log o auditoría

### Triggers de Update

#### BeforeUpdate
- **Propósito**: Validar y preparar datos antes de actualizar un registro existente
- **Casos de uso típicos**:
  - Evitar que ciertos campos se modifiquen (por ejemplo, impedir cambiar el código de un producto después de su creación)
  - Comparar valores antiguos y nuevos para determinar qué cambió
  - Validar que la transición de estado sea permitida (por ejemplo, no permitir pasar de 'Cancelado' a 'Activo')
  - Establecer campos de auditoría (fecha de última modificación, usuario que modificó)
  - Realizar validaciones que dependen de la comparación entre estado anterior y nuevo

#### AfterUpdate
- **Propósito**: Realizar acciones que dependen de que la actualización haya sido exitosamente aplicada
- **Casos de uso típicos**:
  - Actualizar datos derivados en otras tablas (por ejemplo, actualizar total de un pedido cuando cambia un artículo)
  - Registrar cambios importantes para auditoría o historial
  - Notificar a sistemas interesados de que ha ocurrido una modificación significativa
  - Actualizar contadores o resúmenes que dependen de los datos modificados
  - Sincronizar con sistemas externos cuando ocurren cambios específicos

### Triggers de Delete

#### BeforeDelete
- **Propósito**: Verificar que sea seguro eliminar un registro antes de realizar la eliminación
- **Casos de uso típicos**:
  - Verificar que no existan registros dependientes (por ejemplo, no eliminar un cliente que tiene pedidos activos)
  - Confirmar que el registro esté en un estado que permita su eliminación (por ejemplo, no eliminar un pedido ya facturado)
  - Realizar copias de seguridad o archivado antes de la eliminación
  - Validar permisos o restricciones específicas de eliminación

#### AfterDelete
- **Propósito**: Realizar acciones de limpieza o seguimiento después de que el registro ha sido eliminado
- **Casos de uso típicos**:
  - Limpiar registros relacionados que ya no son necesarios (si no se usa eliminación en cascada)
  - Actualizar tablas de resúmenes o contadores (por ejemplo, decrementar contador de productos en una categoría)
  - Registrar la eliminación para auditoría o historial
  - Notificar a sistemas interesados de la eliminación
  - Liberar recursos asociados (archivos temporales, reservaciones, etc.)

## Transaccionalidad y Manejo de Errores

Es crucial entender cómo los triggers interactúan con el sistema de transacciones de GeneXus:

### Atomicidad de la Operación Completa

Todo el pipeline (Rules → Triggers Before → Operación DB → Triggers After) se ejecuta dentro de una misma Unidad de Trabajo (LUW) de GeneXus:
- Si cualquier parte falla y se ejecuta un Rollback, TODAS las cambios se revierten
- Esto incluye cambios hechos por triggers "Before", la operación física en BD, y cambios hechos por triggers "After" si ocurren antes de que se detecte el error
- Sin embargo, si un error ocurre en un trigger "After", los cambios de la operación física en BD Y los triggers "Before" ya se han persistido y formarán parte de la transacción que se debe revertir completamente

### Manejo de Errores en Triggers

- **En Triggers "Before"**: 
  - Usar `Error(...)` cancela la operación y evita que se llegue a la base de datos (no verificado: la documentación leída no lo describe para triggers Before)
  - Cualquier cambio hecho antes del `Error(...)` en el mismo trigger se deshace automáticamente como parte de la cancelación (no verificado)
  
- **En Triggers "After"**:
  - `Error(...)` no puede detener la operación física (ya se persistió; no verificado)
  - Los cambios hechos en triggers "After" forman parte de la transacción y serán deshechos si ocurre un Rollback posterior
  - Es importante manejar errores dentro de los triggers "After" para evitar que problemas en la lógica de seguimiento causen rollbacks innecesarios de operaciones que fueron exitosas en términos de persistencia primaria

## Relación con Otros Conceptos GeneXus

### Comparación con Rules

| Característica | Rules | Triggers |
|----------------|-------|----------|
| **Momento de ejecución** | Antes de cualquier trigger | Antes (Before) o después (After) de la operación DB |
| **Pueden detener la operación** | Sí (con `Error(...)`) | Before: sí con `Error(...)` (no verificado); After no puede detener la operación física |
| **Propósito principal** | Validación de datos y lógica de derivación | Lógica de preparación, seguimiento y reacciones a cambios de persistencia |
| **Contexto** | Disponibles en múltiples objetos (Transaction, Procedure, etc.) | Principalmente en Transactions |
| **Acceso a estado** | Valores actuales de atributos | Before: valores actuales; After: valores después de operación DB |

### Comparación con Procedures

| Característica | Triggers | Procedures |
|----------------|----------|------------|
| **Ejecución** | Automática, en respuesta a eventos | Explícita, cuando se llama |
| **Momento** | Puntos específicos del ciclo de persistencia | Cualquier momento cuando se invoca |
| **Dependencia del contexto** | Altamente ligado al objeto y su estado de persistencia | Independiente; recibe todos los datos necesarios como parámetros |
| **Reutilización** | Baja (específico al objeto y evento) | Alta (puede llamarse desde múltiples lugares) |
| **Complejidad apropiada** | Mejor para lógica específica y focalizada | Mejor para lógica compleja o reutilizable |

## Consideraciones de Diseño y Buenas Prácticas Conceptuales

### Principio de Responsabilidad Única en Triggers

Cada trigger debería tener una razón clara y específica para existir:
- **Antes de Insert**: Preparar el nuevo registro para inserción
- **Después de Insert**: Manejar consecuencias de que un nuevo registro exista
- **Antes de Update**: Validar que la actualización sea permitida y preparar datos
- **Después de Update**: Manejar consecuencias de que un registro haya sido modificado
- **Antes de Delete**: Verificar que sea seguro eliminar
- **Después de Delete**: Manejar limpieza y consecuencias de la eliminación

Un trigger que intenta hacer demasiadas cosas se vuelve difícil de entender, mantener y probar.

### Separación de Preocupaciones

Evitar mezclar diferentes tipos de lógica en el mismo trigger:
- **No mezclar validación con preparación**: Las validaciones complejas pertenecen preferentemente a Rules (que se ejecutan antes) o a Procedures llamados desde triggers cuando sea necesario
- **No mezclar lógica de negocio con auditoría**: La lógica de negocio central debería estar en Procedures; los triggers pueden llamar a Procedures para auditoría o notificaciones
- **No mezclar transacciones locales con operaciones externas**: Largas operaciones (llamadas a APIs externas, procesamiento pesado) deberían delegarse a Procedures asíncronos cuando sea posible

### Manejo de Estados y Transiciones

Los triggers son particularmente útiles para modelar máquinas de estados:
- **BeforeUpdate**: Ideal para validar transiciones de estado permitidas
- **AfterUpdate**: Ideal para registrar cambios de estado o iniciar procesos basados en el nuevo estado
- **Modelado explícito**: Hacer explícitos los estados permitidos y las transiciones entre ellos mejora la mantenibilidad y reduce errores

### Evitando Efectos Secundarios No Deseados

Ciertos patrones pueden causar problemas sutiles:
- **Recursión accidental**: Un trigger AfterInsert que dispara una operación que causa otro INSERT puede crear un bucle
- **Dependencias circulares**: Trigger en tabla A que actualiza tabla B, cuyo trigger actualiza tabla A
- **Bloqueos por recursos**: Triggers que mantienen recursos bloqueados por tiempo excesivo pueden causar deadlocks bajo carga concurrente
- **Operaciones costosas**: Triggers que realizan operaciones costosas en cada inserción/actualización pueden degradar significativamente el rendimiento

## Relación con Otros Conceptos GeneXus

### Integración con Rules y Procedures

Los triggers trabajan en conjunto con otros mecanismos de GeneXus:
- **Rules como primera línea de defensa**: Validaciones básicas y críticas que deben pasar antes de cualquier lógica compleja
- **Triggers Before como preparación**: Lógica que establece el contexto adecuado para la operación física
- **Procedures para lógica compleja**: Operaciones que son demasiado complejas o reutilizables para mantenerse dentro de triggers
- **Triggers After como seguimiento**: Lógica que maneja consecuencias y reacciones después de que la operación ha ocurrido

### Uso en Contexto de Business Components

Cuando se trabaja con Business Components (BCs), es importante entender cómo se relacionan con los triggers:
- Los BCs heredan automáticamente el comportamiento de triggers de su Transaction subyacente
- Al usar `Save()` en un BC, se ejecuta el pipeline completo: Rules → Triggers Before → Operación DB → Triggers After (no verificado)
- Esto significa que la lógica de triggers se ejecuta automáticamente al usar BCs, proporcionando consistencia entre la interfaz de usuario y el acceso programático

## Modelo Mental para Trabajar con Triggers

Para usar efectivamente los triggers, es útil desarrollar este modelo mental:

1. **Preguntar "¿Cuándo debería ocurrir esto lógicamente?"** 
   - Antes de que se guarde: Es preparación o validación que debe ocurrir antes de cambiar el estado persistente
   - Después de que se guarde: Es una consecuencia o reacción al cambio de estado ya ocurrido

2. **Considerar el atomicidad**
   - ¿Esta lógica debería deshacerse si la operación física falla?
   - Si sí, probablemente pertenezca a un Trigger "Before" o a la propia operación principal
   - Si no (por ejemplo, enviar una notificación de éxito), probablemente pertenezca a un Trigger "After"

3. **Evaluar la responsabilidad**
   - ¿Esta lógica pertenece específicamente a este evento de persistencia?
   - ¿O sería mejor colocarla en un Procedure que pueda llamarse desde múltiples lugares?

4. **Considerar el rendimiento y efectos secundarios**
   - ¿Esta operación es rápida y segura para ejecutar en cada inserción/actualización/eliminación?
   - ¿Podría causar problemas bajo carga concurrente o con grandes volúmenes de datos?

Este conocimiento teórico proporciona la base necesaria para comprender y aplicar efectivamente las técnicas operativas detalladas en el skill correspondiente para trabajar con triggers en GeneXus.