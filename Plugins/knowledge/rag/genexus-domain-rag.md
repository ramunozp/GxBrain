<!-- creado por RAMP -->
# Domain RAG — GeneXus

## Definición
Un Domain es un tipo de dato reutilizable basado en tipos nativos u otros dominios. Centraliza validaciones, longitudes y valores enumerados en un único punto.

## Sintaxis GeneXus 18
Un Domain es un objeto con bloque de propiedades vacío de código:
```genexus
// Domain simple (tipo + precisión)
Domain ProductPrice
{
    #Properties
        DataType = "Numeric(10.2)"
        Signed = false
    #End
}

// Domain con valores enumerados
Domain OrderStatus
{
    #Properties
        DataType = "Character(20)"
        EnumValues = "Pending, Order is pending, Pending; Confirmed, Order confirmed, Confirmed; Shipped, Order shipped, Shipped"
    #End
}

// Domain basado en otro Domain (solo se puede extender de otro Domain, nunca de sí mismo)
Domain ProductQuantity
{
    #Properties
        DataType = "PositiveInteger"
    #End
}
```
`EnumValues` lleva entradas separadas por `;`, cada una con `<nombre>, <descripción>, <valor>`. En código, la constante se referencia con punto: `OrderStatus.Pending`.

## Propiedades principales
- `DataType`: Tipo base obligatorio (`VarChar`, `Character`, `Numeric`, `Date`, `DateTime`, `Boolean`, `GUID`) o el nombre de otro Domain
- `Length` / `Decimals` / `Signed`: Para tipos numéricos y de texto
- `EnumValues`: Valores enumerados (ver sintaxis arriba)
- `RegularExpression`: Validación POSIX BRE/ERE
- `Picture`: Formato de visualización
- `Default`: Valor por defecto al crear atributos basados en el Domain
- `Autonumber` no es propiedad de Domain: solo existe en el atributo de una Transaction

## Comportamiento en runtime
- Los atributos basados en un Domain heredan tipo, longitud y validaciones automáticamente
- Un Domain no tiene SourcePart ni código ejecutable; es solo una definición de tipo

## Cómo pedirlo con las tools de GxBrain
La sintaxis de arriba es descriptiva: no se escribe en ningún Part. El dominio se define con parámetros:
`create_object(objectName, objectType="Domain", description, dataType="VarChar(3)", enumValues=[{"name":"Pendiente","value":"PEN","description":"Pendiente"}])`.
Para cambiar uno existente: `update_object_property` con `DataType`, `Length`, `Decimals`, `Signed` o `EnumValues` (lista completa).
`ControlType` y `ControlValues` no hacen falta para un dominio enumerado.
