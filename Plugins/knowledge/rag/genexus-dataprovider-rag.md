<!-- creado por RAMP -->
# DataProvider en GeneXus: Fundamentos Teóricos

## ¿Qué es un DataProvider?

Un DataProvider es un objeto de GeneXus que permite definir consultas de datos de forma declarativa, similar a SQL pero integrado directamente en el lenguaje GeneXus. En lugar de escribir procedimientos imperativos que iteran sobre registros, un DataProvider especifica qué datos se desean obtener y GeneXus genera el código de acceso necesario.

## Principios Fundamentales

### Programación Declarativa vs Imperativa

Los DataProviders representan un enfoque declarativo para el acceso a datos:
- **Imperativo**: Describe *cómo* obtener los datos (iterar, filtrar, acumular)
- **Declarativo**: Describe *qué* datos se desean obtener (condiciones, ordenamiento, agrupación)

Esta abstracción permite que el desarrollador se enfoque en el resultado deseado plutôt que en el mecanismo de obtención.

### Integración con el Lenguaje GeneXus

Los DataProviders están profundamente integrados en el lenguaje GeneXus:
- Utilizan la misma sintaxis de condiciones que Rules y Triggers
- Pueden referirse directamente a atributos de transacciones y variables
- El resultado puede ser asignado directamente a variables, SDTs o utilizado en expresiones
- Se benefician del mismo control de tipos y validación que el resto del lenguaje

## Componentes de un DataProvider

### Especificación de Resultados

Un DataProvider define exactamente qué datos se desean obtener:
- Atributos específicos de una o más transacciones
- Expresiones calculadas (sumas, promedios, concatenaciones, etc.)
- Valores constantes o de variables
- SDTs para estructurar resultados complejos

### Condiciones de Filtrado (WHERE)

Las condiciones especifican qué registros deben incluirse en el resultado:
- Comparaciones simples (=, <>, <, >, <=, >=)
- Condiciones compuestas (AND, OR, NOT)
- Subconsultas para filtros complejos
- Funciones y expresiones en condiciones

### Ordenamiento (ORDER BY)

El ordenamiento especifica la secuencia en que se presentarán los resultados:
- Orden ascendente o descendente
- Por uno o más atributos
- Puede incluir expresiones calculadas

### Agrupamiento y Agregación (GROUP BY)

Para operaciones de resumen:
- **GROUP BY**: Define los grupos sobre los que se aplicarán las funciones de agregación
- **Funciones de Agregación**: SUM, COUNT, AVG, MAX, MIN, etc.
- **HAVING**: Filtra los grupos después de aplicar la agregación (similar a WHERE pero para grupos)

### Uniones (JOINs)

Para combinar datos de múltiples transacciones:
- **INNER JOIN**: Solo registros que coinciden en ambas transacciones
- **LEFT JOIN (LEFT OUTER)**: Todos los registros de la transacción izquierda, más coincidencias de la derecha
- **RIGHT JOIN (RIGHT OUTER)**: Todos los registros de la transacción derecha, más coincidencias de la izquierda
- **FULL JOIN (FULL OUTER)**: Todos los registros de ambas transacciones

## Flujo de Ejecución

Cuando se invoca un DataProvider, GeneXus sigue este proceso interno:

1. **Análisis de la Especificación**: Interpreta las cláusulas SELECT, FROM, WHERE, GROUP BY, HAVING, ORDER BY
2. **Optimización de Consulta**: Aplica optimizaciones basadas en índices, estadísticas y reescritura de expresiones
3. **Generación de SQL**: Produce una consulta SQL equivalente que se ejecuta contra la base de datos
4. **Ejecución**: Envía la consulta al motor de base de datos y recibe los resultados
5. **Mapeo de Resultados**: Convierte los resultados de la base de datos en el formato especificado (atributos individuales, SDTs, etc.)
6. **Devolución de Resultados**: Retorna los resultados al llamador en el formato especificado

## Manejo de Resultados

Los DataProviders pueden devolver resultados en varios formatos:

### Resultados Escalares
Un solo valor (por ejemplo, un conteo o una suma)

### Resultados de Fila Única
Un registro con múltiples atributos (similar a una instancia de transacción)

### Resultados Múltiples (Colección)
Varios registros, cada uno con la misma estructura (similar a un For Each)

### Resultados Jerárquicos
Datos con relaciones padre-hijo (por ejemplo, facturas con sus líneas)

## Relación con Otros Conceptos GeneXus

Los DataProviders se integran con varios componentes de la plataforma GeneXus:

- **Transacciones**: Los DataProviders consultan datos de transacciones existentes
- **SDTs**: Los resultados pueden estructurarse utilizando SDTs para mayor legibilidad y reutilización
- **Procedures**: Los DataProviders se utilizan comúnmente dentro de Procedures para obtener datos
- **Web Panels**: Los resultados de DataProviders pueden mostrarse directamente en grids o utilizzados para poblar controles
- **Business Components**: Aunque los BC proporcionan acceso a datos, los DataProviders ofrecen una alternativa más flexible para consultas complejas
- **Reportes**: Los DataProviders son frecuentemente utilizados como fuente de datos para reportes

## Ventajas sobre SQL Nativo

Aunque GeneXus permite escribir SQL nativo mediante ciertos objetos, los DataProviders ofrecen varias ventajas:

1. **Independencia de la Plataforma**: El mismo DataProvider puede generar SQL optimizado para diferentes motores de base de datos
2. **Integración con el Lenguaje**: Mejor control de tipos, autocompletado y detección de errores en tiempo de desarrollo
3. **Mantenimiento**: Los cambios en el esquema de la base de datos son manejados de forma más consistente
4. **Legibilidad**: La sintaxis declarativa suele ser más intuitiva que el SQL equivalente para consultas complejas
5. **Seguridad**: Reduce el riesgo de inyección SQL ya que GeneXus maneja la construcción de la consulta

Este conocimiento teórico proporciona la base necesaria para comprender y aplicar efectivamente las técnicas operativas detalladas en el skill correspondiente para usar DataProviders en GeneXus.

---

# Parm() en GeneXus

## ¿Qué es Parm()?

Parm() define los parámetros de entrada y salida de un Procedure en la sección de Rules. Es la interfaz de comunicación del Procedure con el exterior.

## Formato estándar (multilínea)

```geneexus
Procedure CalcularTotal
  parm(
      in: &pPrecio (Numeric)(10,2),     // Precio unitario del producto
      in: &pCantidad (Numeric)(10),      // Cantidad de unidades
      in: &pDescuento (Numeric)(5,2),    // Porcentaje de descuento
      out: &oSubtotal (Numeric)(12,2),   // Subtotal sin descuento
      out: &oTotal (Numeric)(12,2),      // Total con descuento aplicado
      out: &oMensaje                     // Mensaje de resultado
      );
```

## Direcciones de parámetros

| Dirección | Sintaxis | Prefijo | Lectura | Escritura |
|-----------|----------|---------|---------|-----------|
| Entrada | `in: &nombre` | &p | Sí | No |
| Salida | `out: &nombre` | &o | No | Sí |
| Entrada/Salida | `inout: &nombre` | &io | Sí | Sí |

## Ejemplo: Procedure completo con Parm()

```geneexus
Procedure ProcesarPedido
  /*
   * Procesa un pedido, calcula impuestos y actualiza inventario
   *
   * Parámetros:
   *   in:  &pPedidoId     // ID del pedido a procesar
   *   in:  &pUsuarioId    // ID del usuario que procesa
   *   out: &oExito        // True si se procesó correctamente
   *   out: &oMensaje      // Mensaje descriptivo del resultado
   *   out: &oTotal        // Monto total procesado
   */

  parm(
      in: &pPedidoId (Numeric)(10),         // ID del pedido
      in: &pUsuarioId (Numeric)(10),        // Usuario que procesa
      out: &oExito Boolean,                 // Resultado de la operación
      out: &oMensaje (Character)(200),      // Mensaje para el usuario
      out: &oTotal (Numeric)(12,2)          // Total procesado
      );

  // Validar parámetros
  If &pPedidoId <= 0
    &oExito = false
    &oMensaje = 'ID de pedido inválido'
    Return
  EndIf

  &oExito = true
  &oMensaje = 'Pedido procesado correctamente'
  Return
```

## Errores comunes
- Parm() en una línea → difícil de leer y mantener
- Parámetros sin tipo → error de compilación
- Parámetros sin prefijo &p/&o/&io → no se distingue dirección
- Más de 7 parámetros → interfaz compleja y difícil de usar
- Sin comentarios en parámetros → no se entiende el propósito
- `);` en la misma línea del último parámetro → formato incorrecto

