<!-- creado por RAMP -->
# DataSelector en GeneXus

## ¿Qué es un DataSelector?
Un DataSelector encapsula criterios de filtro y ordenamiento reutilizables en una definición declarativa. Se puede aplicar a `For Each`, `DataProvider` y otros objetos de consulta.

### Ejemplo de definición
```
DataSelector ClientesActivos
{
    Filters
        where ClienteActivo = true
    Order
        order ClienteNombre
}
```

### Uso desde un For Each
```
// Sin DataSelector:
For Each Cliente
    where ClienteActivo = true
    order ClienteNombre
    ...
EndFor

// Con DataSelector:
For Each Cliente
    [DataSelector(ClientesActivos)]
    ...
EndFor
```

- **Definición única**: Los criterios de selección se definen una sola vez
- **Uso múltiple**: Se aplican desde cualquier For Each o DataProvider
- **Mantenimiento centralizado**: Un cambio en el DataSelector afecta a todos sus usos

## DataSelector como Patrón de Diseño

### Especificación (Specification Pattern)

El DataSelector sigue el patrón Specification:
- Define una especificación reutilizable (condiciones de filtrado)
- Puede combinarse con otras especificaciones
- Se aplica a una consulta para restringir resultados

### DataSelector vs Query Object

| Aspecto | DataSelector | Query Object |
|---------|-------------|--------------|
| Definición | Declarativa (en el objeto) | Generalmente código |
| Reutilización | Alta (objeto GeneXus) | Media |
| Composición | Simple (AND de condiciones) | Flexible |
| Testing | Difícil (integrado) | Fácil (aislado) |

## Funcionamiento Interno

Cuando se usa un DataSelector en un For Each:

1. GeneXus resuelve el DataSelector en tiempo de compilación
2. Las condiciones del DataSelector se agregan al Where del For Each
3. Si hay condiciones adicionales en el For Each, se combinan con AND
4. El ordenamiento del DataSelector se aplica (a menos que se sobreescriba)

## DataSelector vs Procedure de Filtrado

| Aspecto | DataSelector | Procedure |
|---------|-------------|-----------|
| Propósito | Filtrar datos en consultas | Lógica de negocio |
| Sintaxis | Declarativa (condiciones) | Imperativa (código) |
| Performance | Optimizado por GeneXus | Manual |
| Flexibilidad | Limitada a filtros | Completa |
| Reutilización | Como objeto GeneXus | Como llamado |

## Buenas Prácticas

### Cuándo usar DataSelector

- Filtros que se repiten en 3+ lugares
- Criterios de ordenamiento estándar
- Combinaciones comunes de condiciones

### Cuándo NO usar DataSelector

- Consultas altamente dinámicas
- Lógica de filtrado compleja con if/else
- Cuando el rendimiento requiere optimización manual específica
