<!-- creado por RAMP -->
# DataSelector en GeneXus

## ¿Qué es un DataSelector?
Un DataSelector encapsula criterios de filtro y ordenamiento reutilizables en una definición declarativa. Se puede aplicar a `For Each`, `DataProvider` y otros objetos de consulta.

### Estructura
```
DataSelector ClientesActivos
{
    #Parameters
    #End

    #Conditions
        ClienteActivo = true;
    #End

    #Orders
        ClienteNombre;
    #End

    #DefinedBy
    #End

    #Properties
    #End
}
```
Este texto describe el objeto completo; no se escribe como código. Las condiciones se agregan una a una con `add_dataselector_condition` (y `definedByAttribute` para la tabla base).

- `#Parameters`: entradas que empiezan con `&` y tienen `DataType`; omitir si no hay parámetros dinámicos.
- `#Conditions`: una condición por línea, terminada en `;`; las líneas se combinan con AND.
- `#Orders`: atributos separados por coma, terminados en `;`; entre paréntesis = descendente.
- `#DefinedBy`: atributos que definen la tabla base; debe quedar vacío si la tabla base es inequívoca.
- Todo atributo usado debe existir en una Transaction.

### Ejemplo con parámetros
```
DataSelector VentasEnRango
{
    #Parameters
        &FechaDesde [ DataType = 'DateTime' ]
        &FechaHasta [ DataType = 'DateTime' ]
    #End

    #Conditions
        VentaFecha >= &FechaDesde;
        VentaFecha <= &FechaHasta;
    #End

    #Orders
    #End

    #DefinedBy
    #End
}
```

### Uso
- `For Each Cliente Using ClientesActivos() ... EndFor`
- DataProvider: `Cliente Using ClientesActivos() { ... }`
- Agregados: `Average(CustomerAge, SelectPremiumCustomers(), 0)`

- **Definición única**: los criterios se escriben una vez y se reutilizan con `Using`.
- **Mantenimiento centralizado**: un cambio en el DataSelector afecta a todos sus usos.

## DataSelector como Patrón de Diseño

### Especificación (Specification Pattern)

El DataSelector sigue el patrón Specification:
- Define una especificación reutilizable (condiciones de filtrado)
- Puede combinarse con otras especificaciones
- Se aplica a una consulta para restringir resultados

## Buenas Prácticas

### Cuándo usar DataSelector

- Filtros que se repiten en 3+ lugares
- Criterios de ordenamiento estándar
- Combinaciones comunes de condiciones

### Cuándo NO usar DataSelector

- Consultas altamente dinámicas
- Lógica de filtrado compleja con if/else
- Cuando el rendimiento requiere optimización manual específica

## Fuente
Referencia de GeneXus 18, objeto DataSelector.
