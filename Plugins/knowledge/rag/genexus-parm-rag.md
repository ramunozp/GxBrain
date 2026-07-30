<!-- creado por RAMP -->
# Parm RAG — GeneXus

## Definición
`parm()` define los parámetros de entrada y salida de un Procedure. Se escribe en la sección Rules del objeto.

## Sintaxis (formato multilínea obligatorio)
```genexus
parm(
    in: &pNombre       (Numeric(10)),   // descripción del parámetro
    out: &oResultado   (VarChar(100)),  // descripción del resultado
    inout: &ioContador (Numeric(5))     // entrada y salida
    );
```

Un solo espacio después de `in:`/`out:`/`inout:`, siempre — NUNCA rellenar ahí para alinear los
nombres de variable. Lo que se alinea en columna son los **comentarios**, agregando el relleno
después de la variable/tipo (antes de `//` o `/* */`).

## Direcciones de parámetros

| Dirección | Sintaxis | Prefijo convencional | Lectura | Escritura |
|-----------|----------|---------------------|---------|-----------|
| Entrada | `in:` | `&p` (ej: `&pId`) | Sí | No |
| Salida | `out:` | `&o` (ej: `&oTotal`) | No | Sí |
| Entrada/Salida | `inout:` | `&io` (ej: `&ioContador`) | Sí | Sí |

## Tipos válidos de parámetros
- Primitivos: `Numeric(10)`, `VarChar(100)`, `Character(50)`, `Date`, `Boolean`, `GUID`
- SDTs: `&pDatos (ClienteDto)`, `&pItems (Collection of ItemDto)`
- Collections: `&pLista (Collection of VarChar(100))`

## Reglas de formato

| Regla | Correcto | Incorrecto |
|-------|----------|------------|
| Un parámetro por línea con tab | ✓ | `parm(in:&x, out:&y);` |
| Dirección explícita en cada parámetro | `in: &pId` | `&pId` sin dirección |
| Tipo explícito | `(Numeric(10))` | sin tipo → error de compilación |
| `);` en línea propia | ✓ | `...&oTotal (Numeric(12,2)));` |
| Prefijos convencionales | `&pNombre`, `&oResultado` | `&nombre`, `&resultado` |
| Un solo espacio después de `in:`/`out:`/`inout:` | `in: &pId`, `out: &oTotal` | `in:  &pId` (relleno para alinear el nombre con `out:`) |
| Comentarios alineados en columna (relleno DESPUÉS de la variable/tipo, no después de la dirección) | `in: &pId    (Numeric(10)), // ...` | relleno pegado a `in:`/`out:` en vez de al comentario |

## Convenio de cantidad
Máximo 7 parámetros por legibilidad. Si se necesitan más, agrupar en un SDT. No es límite del compilador.

## Ejemplo completo
```genexus
parm(
    in: &pPedidoId   (Numeric(10)),     // ID del pedido a procesar
    in: &pUsuarioId  (Numeric(10)),     // Usuario que procesa
    out: &oExito     Boolean,           // True si se procesó correctamente
    out: &oMensaje   (Character(200)),  // Mensaje para el usuario
    out: &oTotal     (Numeric(12,2))    // Total procesado
    );
```

## Errores comunes
- `parm()` en una sola línea → difícil de leer, no cumple standard
- Parámetros sin tipo → error de compilación en GeneXus
- Parámetros sin prefijo `&p`/`&o`/`&io` → no se distingue la dirección visualmente
- `);` en la misma línea del último parámetro → formato incorrecto
- Más de 7 parámetros sin agrupar en SDT → interfaz compleja
