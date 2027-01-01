<!-- creado por RAMP -->
# Procedure RAG — GeneXus

## Definición
Un Procedure contiene código ejecutable para lógica de negocio, manipulación de datos e implementación de servicios.

## Sintaxis
```genexus
Procedure <name>
{
    <code>
    #Rules
        parm(in: &param, out: &result);
    #End
    #Variables
        Var [ DataType = 'Numeric(10.0)' ]
    #End
    #Properties
        MainProgram = true
    #End
}
```

## Llamar a otro objeto (Call)
Existen dos formas:
- **Llamada estática (la normal):** `NombreObjeto(parm1, ..., parN)`, con el nombre fijo en tiempo de diseño. Ej:
  `P_Impuesto(&pMonto, &pPorcentaje, &oTotalConImpuesto)`. Si el último parámetro es `out:`, también puede
  escribirse como asignación: `&oTotalConImpuesto = P_Impuesto(&pMonto, &pPorcentaje)`.
- **Llamada dinámica:** `Call(&NombreVariable, parm1, ..., parN)`, solo cuando el nombre del objeto está en una
  variable de tipo texto. No usarla si el nombre es fijo.
- Los argumentos son posicionales (no se admiten argumentos con nombre) y deben coincidir con el `parm()` del objeto llamado.
- Fuente: documentación oficial de GeneXus, comando Call (https://docs.genexus.com/en/wiki?8260%2CCall+command=).

## CRUD con For Each vs BC
| Operación | For Each | Business Component |
|-----------|----------|-------------------|
| Create | `New ... EndNew` | `&var = new(); &var.Save()` |
| Read | `For Each ... EndFor` | `&var.Load(&id)` |
| Update | `For Each ... EndFor + Commit` | `&var.Save()` |
| Delete | `For Each ... Delete EndFor` | `&var.Delete()` |

## For Each — sintaxis completa

### Estructura
```text
For Each [<NombreTabla>]
    [order <atributo> [asc|desc]]
    [where <condición>]
    [defined by <atributos>]
    // código que itera los registros
EndFor
```

### Tabla base
`<NombreTabla>` es la tabla sobre la que itera el `For Each`. Ej: `For Each AsignacionViaje`. Viene INMEDIATAMENTE después de `For Each` — en la misma línea, sin cláusula previa.

**CRÍTICO: el nombre de tabla para `For Each` NO es el nombre físico de la tabla en base de datos.** `find_attribute_usage` devuelve dos campos diferentes:
- `table`: nombre FÍSICO de la tabla en BD (ej. `AsignacionViajeEntregas`). **NUNCA** usar este valor en un `For Each`.
- `transaction`: nombre de la Transaction en GeneXus (ej. `AsignacionViaje`). Este es el nombre correcto.

Reglas para determinar el nombre de tabla desde `find_attribute_usage`:
1. Si los atributos del `For Each` pertenecen a varios niveles de la misma Transaction (levelIndex mixtos 0 y 1+), la tabla base es el nombre de la Transaction directamente: `For Each <transaction>` (ej. `For Each AsignacionViaje`).
2. Si TODOS los atributos pertenecen a un subnivel específico (mismo levelIndex > 0), usa notación con punto: `For Each <transaction>.<LevelName>` (ej. `For Each Invoice.Line`). El `LevelName` se obtiene de `get_transaction_levels`, NO del campo `table`.
3. **NUNCA** uses el valor del campo `table` de `find_attribute_usage` directamente — GeneXus rechazará el código con `'<tableName>' is not a transaction or transaction level`.

Ejemplo real de error:
```genexus
// INCORRECTO — usa nombre físico de tabla (rechazado por GeneXus)
For Each AsignacionViajeEntregas order AsigFecha
    &Fecha = AsigFecha
EndFor

// CORRECTO — usa nombre de Transaction (atributos en niveles mixtos)
For Each AsignacionViaje order AsigFecha
    &Fecha = AsigFecha
EndFor
```

### Order
`order <atributo>` es la cláusula de ORDENAMIENTO. **NO es el nombre de la tabla base.** Va en una línea separada, DESPUÉS de la tabla base. Ejemplo:
```
For Each Cliente
    order ClienteNombre
    ...
EndFor
```

Si ves `For Each order Algo` sin un nombre de tabla entre `For Each` y `order`, **la tabla base NO está definida**. El `order Algo` es solo ordenamiento, no identifica la tabla.

### Where
`where <condición>` filtra registros. Solo se incluyen los que cumplen la condición. Va después de `order` (si existe). Ej: `where ClienteActivo = true`

### Defined by
`defined by <att1, att2, ...>` fuerza la navegación por atributos específicos para identificar la tabla sin ambigüedad. Va al final, después de `where`/`order`. Documentado en detalle en `genexus-foreach-definedby-rag.md`.

### Ejemplos completos
```
// Correcto: tabla base + order
For Each Cliente
    order ClienteNombre
    &Nombre = ClienteNombre
EndFor

// Correcto: tabla base + order + where (order siempre antes de where)
For Each AsignacionViaje
    order AsigFecha
    where AsignacionViajeId = &pId
    &EntrId = EntrId
EndFor

// INCORRECTO: falta la tabla base — order no es una tabla
For Each order AsigFecha
    &EntrId = EntrId
EndFor

// CORRECCIÓN del caso anterior: agregar la tabla base
For Each Entrega           // ← tabla base agregada
    order AsigFecha         // ← esto es solo ordenamiento
    &EntrId = EntrId
EndFor
```

## Reglas oficiales del Procedure
- Secciones del objeto: código, `#Rules` (parm y reglas), `#Conditions`, `#Variables`, `#Layout` (solo si usa `Print`, `Header` o `Footer`), `#Properties` y `#Documentation`.
- Se ejecuta cuando otro objeto lo llama. Solo se expone como Web Service si se configura de forma explícita (propiedad Expose as Web Service); por defecto se referencia desde un objeto API.
- `For Each` sirve para filtrar datos, no para navegar ni unir tablas: no hay JOIN SQL.
- CRUD: usa Business Component si la Transaction tiene BC habilitado; si no, usa `For Each` / `New`.
- Parámetros de atributo: los PK/FK se pasan en `parm` sin `&` y como `in:`, p. ej. `parm(in: CustomerId, out: &Discount);`. El atributo se instancia con el valor recibido y cada `For Each` filtra por él sin `where`. Nunca se definen atributos como `out:` o `inout:`.
- Subrutinas: `Sub` con el comentario `/* signature */`; se invocan con `Do <nombre>`, sin parámetros (usan variables globales).
- Las variables estándar (`&Pgmname`, `&Err`, `&ErrMsg`, etc.) se incluyen según el contexto del procedure; ver `genexus-variable-rag.md`.

## Referencias
- Comando Call: https://docs.genexus.com/en/wiki?8260%2CCall+command=


---

# Parm() en GeneXus

## ¿Qué es Parm()?

Parm() define los parámetros de entrada y salida de un Procedure en la sección de Rules. Es la interfaz de comunicación del Procedure con el exterior.

## Formato estándar (multilínea)

`parm()` lleva solo la dirección y el nombre. **No lleva tipo**: el tipo (Numeric, Character, Boolean, etc.) se declara
en la variable, con `add_variable` o en la sección de variables del objeto.

```geneexus
Procedure CalcularTotal
  parm(
      in: &pPrecio,        // Precio unitario del producto
      in: &pCantidad,      // Cantidad de unidades
      in: &pDescuento,     // Porcentaje de descuento
      out: &oSubtotal,     // Subtotal sin descuento
      out: &oTotal,        // Total con descuento aplicado
      out: &oMensaje       // Mensaje de resultado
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
   *   in: &pPedidoId    // ID del pedido a procesar
   *   in: &pUsuarioId   // ID del usuario que procesa
   *   out: &oExito      // True si se procesó correctamente
   *   out: &oMensaje    // Mensaje descriptivo del resultado
   *   out: &oTotal      // Monto total procesado
   */

  parm(
      in: &pPedidoId,         // ID del pedido
      in: &pUsuarioId,        // Usuario que procesa
      out: &oExito,           // Resultado de la operación
      out: &oMensaje,         // Mensaje para el usuario
      out: &oTotal            // Total procesado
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

## Sintaxis de control (obligatorio, error real reproducido)
- `If <condición>` — SIN la palabra `then`. GeneXus NO es Basic/Pascal. Nunca escribir `If ... then`.
- Cierra con `EndIf` (una palabra). `ElseIf` NO EXISTE (error real reproducido dos veces: GeneXus 18
  U14 lo rechaza con `Invalid attribute 'ElseIf'`) — para "else if" hay que anidar un `If` propio
  dentro del `Else`, con su propio `EndIf` de cierre.
- Ejemplo correcto:
  ```genexus
  If &pMonto <= 0
      &oResultado = 0
  Else
      If &pMonto <= 1000
          &oResultado = &pMonto * 1.05
      Else
          &oResultado = &pMonto * 1.10
      EndIf
  EndIf
  ```

## Errores comunes
- `If ... then` (con "then") → GeneXus no tiene esa palabra clave, error de compilación real
- Escribir `ElseIf` (esa palabra clave NO EXISTE en GeneXus) → error de compilación real
  (`Invalid attribute 'ElseIf'`); usar `Else` + `If` anidado, cada uno con su propio `EndIf`
- Parm() en una línea → difícil de leer y mantener
- Poner el tipo dentro de `parm()`, con paréntesis después de la variable → no es la forma de GeneXus; el tipo va en la variable
- Parámetro sin `in:`/`out:`/`inout:` → GeneXus lo toma como `inout`; escribir la dirección explícitamente
- Parámetros sin prefijo &p/&o/&io → no se distingue dirección
- Más de 7 parámetros → interfaz compleja y difícil de usar
- Sin comentarios en parámetros → no se entiende el propósito
- `);` en la misma línea del último parámetro → formato incorrecto

## WWP Generated Block

WorkWithPlus (DVelop) delimits generated code with:
- `/* Generated by DVelop Work With Plus Pattern [Start] - Do not change */`
- `/* Generated by DVelop Work With Plus Pattern [End] - Do not change */`

RULE: Never modify/delete code between `/* Generated by DVelop Work With Plus Pattern [Start] - Do not change */` and `/* Generated by DVelop Work With Plus Pattern [End] - Do not change */`.
Custom code must go BEFORE `/* Generated by DVelop Work With Plus Pattern [Start] - Do not change */` or AFTER `/* Generated by DVelop Work With Plus Pattern [End] - Do not change */` only.

