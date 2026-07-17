# Parm — Declaracion de parametros

## Definicion
Parm() define los parametros de entrada y salida de un Procedure o WebPanel.

## Sintaxis
```genexus
Sub 'Main'
    parm(in: &ClienteId, inout: &ClienteData, out: &Error);
EndSub
```

## Direcciones
| Direction | Descripcion | Obligatorio |
|-----------|-------------|-------------|
| in | Entrada (default) | Si |
| out | Salida | Si |
| inout | Entrada y salida | Si |

## Orden de parametros
1. Todos los `in` primero
2. Luego los `inout`
3. Finalmente los `out`

## Reglas TDD
- Al menos un parametro definido
- Tipos de datos consistentes con el uso
- No usar variables globales como parametros

## Ejemplo standard
```genexus
Sub 'Main'
    parm(in: &ProductId,
         in: &Quantity,
         out: &Total,
         out: &ErrorMessage);
EndSub
```

## Keywords
Parm, Parameter, in, out, inout, Procedure, WebPanel, Sub