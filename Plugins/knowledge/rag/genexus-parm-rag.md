<!-- creado por RAMP -->
# Parm RAG — GeneXus

## Definición
`parm()` define los parámetros de entrada y salida de un Procedure. Se escribe en la sección Rules del objeto.

## Sintaxis (formato multilínea obligatorio)
```genexus
parm(
    in: &pNombre,        // descripción del parámetro
    out: &oResultado,    // descripción del resultado
    inout: &ioContador   // entrada y salida
    );
```

Un solo espacio después de `in:`/`out:`/`inout:`, siempre — NUNCA rellenar ahí para alinear los
nombres de variable. Lo que se alinea en columna son los **comentarios**, agregando el relleno
después de la variable (antes de `//` o `/* */`).

`parm()` solo lleva dirección y nombre. El tipo se declara en la variable (con `add_variable`), no dentro de `parm()`.

## Direcciones de parámetros

| Dirección | Sintaxis | Prefijo convencional | Lectura | Escritura |
|-----------|----------|---------------------|---------|-----------|
| Entrada | `in:` | `&p` (ej: `&pId`) | Sí | No |
| Salida | `out:` | `&o` (ej: `&oTotal`) | No | Sí |
| Entrada/Salida | `inout:` | `&io` (ej: `&ioContador`) | Sí | Sí |

## Tipos de parámetros
El tipo de cada parámetro se define en su variable, no en `parm()`. Los tipos que puede tener una variable son: primitivos (Numeric, Character, VarChar, Date, Boolean, GUID), SDT, Collection.
Ejemplo: la variable `&pNombre` se crea como Character(50) y en `parm()` se escribe solo `in: &pNombre`.

## Reglas de formato

| Regla | Correcto | Incorrecto |
|-------|----------|------------|
| Un parámetro por línea con tab | ✓ | `parm(in:&x, out:&y);` |
| Dirección explícita en cada parámetro | `in: &pId` | `&pId` sin dirección |
| Solo dirección y nombre en `parm()` | `in: &pId` | `in: &pId (Numeric(10))` (el tipo va en la variable) |
| `);` en línea propia | ✓ | `...&oTotal (Numeric(12,2)));` |
| Prefijos convencionales | `&pNombre`, `&oResultado` | `&nombre`, `&resultado` |
| Un solo espacio después de `in:`/`out:`/`inout:` | `in: &pId`, `out: &oTotal` | `in:  &pId` (relleno para alinear el nombre con `out:`) |
| Comentarios alineados en columna (relleno DESPUÉS de la variable, no después de la dirección) | `in: &pId         // ...` | relleno pegado a `in:`/`out:` en vez de al comentario |

## Convenio de cantidad
Máximo 7 parámetros por legibilidad. Si se necesitan más, agrupar en un SDT. No es límite del compilador.

## Ejemplo completo
```genexus
parm(
    in: &pPedidoId,      // ID del pedido a procesar (variable Numeric de 10 dígitos)
    in: &pUsuarioId,     // Usuario que procesa (variable Numeric de 10 dígitos)
    out: &oExito,        // True si se procesó correctamente (variable Boolean)
    out: &oMensaje,      // Mensaje para el usuario (variable Character de 200)
    out: &oTotal         // Total procesado (variable Numeric 12,2)
    );
```

## Errores comunes
- `parm()` en una sola línea → difícil de leer, no cumple standard
- Escribir el tipo dentro de `parm()` (`in: &x (Numeric(10))`) → no es la forma de GeneXus; el tipo va en la variable
- Parámetro sin `in:`/`out:`/`inout:` → GeneXus lo toma como `inout`
- Parámetros sin prefijo `&p`/`&o`/`&io` → no se distingue la dirección visualmente
- `);` en la misma línea del último parámetro → formato incorrecto
- Más de 7 parámetros sin agrupar en SDT → interfaz compleja
