<!-- creado por RAMP -->
# Domain RAG — GeneXus

## Definición
Un Domain es un tipo de dato reutilizable basado en tipos nativos u otros dominios. Centraliza validaciones, longitudes y valores enumerados en un único punto.

## Sintaxis GeneXus 18
```genexus
// Domain simple (tipo + longitud)
Domain NombreCliente VarChar(100)

// Domain numérico
Domain Monto Numeric(12.2)

// Domain con valores enumerados
Domain EstadoPedido Numeric(1)
    Values
        1 : 'Pendiente'
        2 : 'Procesado'
        3 : 'Cancelado'
    EndValues

// Domain basado en otro Domain
Domain CodigoProducto NombreCliente
```

## Propiedades principales
- `DataType`: Tipo base obligatorio (`VarChar`, `Numeric`, `Date`, `DateTime`, `Boolean`, `GUID`)
- `Length` / `Decimals`: Para tipos numéricos
- `EnumValues`: Valores enumerados (clave:etiqueta)
- `RegularExpression`: Validación POSIX BRE/ERE
- `Default`: Valor por defecto al crear atributos basados en el Domain

## Comportamiento en runtime
- Los atributos basados en un Domain heredan tipo, longitud y validaciones automáticamente
- Los `EnumValues` se validan en tiempo de ejecución; valores inválidos generan error de negocio
- Un Domain no tiene SourcePart ni código ejecutable; es solo una definición de tipo

## Referencias
- Standard: `knowledge/standards/domain_standard.md`
