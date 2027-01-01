<!-- creado por RAMP -->
# Atributos en GeneXus: Fundamentos Teóricos

## ¿Qué es un Atributo?

Un atributo en GeneXus representa la unidad mínima de información persistente en el modelo de datos. A diferencia de las variables (que son efímeras), los atributos tienen persistencia en la base de datos y pueden ser referenciados globalmente en toda la Knowledge Base.

## Naturaleza de los Atributos

### Atributos como Metadatos Globales

Los atributos se definen a nivel de KB (no a nivel de objeto), lo que significa:
- Un atributo puede ser usado por múltiples Transactions
- Un cambio en la definición del atributo afecta a todos los objetos que lo usan
- El tipo de dato, longitud y dominio son consistentes en toda la KB

### Atributos vs Columnas Físicas

GeneXus abstrae la correspondencia entre atributos y columnas de base de datos:
- Un atributo puede mapearse a diferentes columnas según el generador
- El nombre físico en BD puede ser diferente al nombre lógico del atributo
- GeneXus maneja automáticamente las conversiones de tipo

## Taxonomía de Atributos

### Por Origen

1. **Atributos Base**: Definidos explícitamente por el desarrollador, con tipo de dato
   ```geneexus
   Transaction Cliente
   {
       ClienteId*      [ DataType = 'Numeric(10.0)', Autonumber = 'True' ]
       ClienteNombre!  [ DataType = 'VarChar(100)' ]
   }
   ```

2. **Atributos Derivados (fórmula)**: Calculados a partir de otros atributos; no se guardan salvo con `Redundant`. Ver «Fórmula de atributo» más abajo.

### Por Uso

1. **Atributos de Identificación**: Llaves primarias y únicas
2. **Atributos Descriptivos**: Nombres, descripciones
3. **Atributos de Medición**: Cantidades, montos, fechas
4. **Atributos de Estado**: Flags, estados, tipos
5. **Atributos de Relación**: Foreign keys

## Atributos vs Variables

La distinción entre atributos y variables es fundamental en GeneXus:

| Característica | Atributo | Variable |
|----------------|----------|----------|
| Persistencia | Sí | No |
| Alcance | Global (KB) | Local (objeto) |
| Ciclo de vida | Permanente | Durante ejecución |
| Tipo | Fijo en toda la KB | Puede variar por objeto |
| Indexable | Sí | No |
| Referenciable | Desde cualquier objeto | Solo en el objeto actual |

## Llaves primarias (PK) y foráneas (FK)

### PK — Primary Key
En la estructura de una Transaction, la clave se marca con `*` (una o más, al inicio del nivel). Toda Transaction necesita al menos una clave.
```
Transaction Cliente
    ClienteId *           // ← PK
    ClienteNombre
    ClienteActivo
```

Con las tools de GxBrain, `create_object` crea sola la clave `<Transaction>Id` (marcada como clave). No agregues otra clave: para ajustar tipo o descripción de la clave existente, usa `add_transaction_attribute` con `isPrimaryKey: true` sobre el mismo nombre.

La clave compuesta (varias `*`) existe en GeneXus, pero conviene evitarla cuando sea posible, y no uses una FK como parte de la clave compuesta:
```
Transaction Inscripcion
    AlumnoId *            // PK compuesta
    CursoId *             // PK compuesta
    InscripcionFecha
```

`Autonumber = 'True'` solo aplica a la clave de primer nivel de tipo `Numeric(X.0)`. En subniveles la numeración se hace con la regla `Serial`.

### FK — Foreign Key
GeneXus infiere la FK por **convención de nombres**: si un atributo se llama igual que la PK de otra Transaction, automáticamente es FK:
```
Transaction Venta
    VentaId *
    ClienteId []          // FK → Transaction Cliente (porque ClienteId es PK de Cliente)
    VentaFecha
    VentaTotal
```
Con `[]` la FK hereda el tipo de la PK referenciada; no se le pone `DataType`.

### Nullable
Un atributo se declara nullable con `?` en la estructura. Sin `?` no admite nulos (NOT NULL en BD). La clave (PK) nunca es nullable.
```
Transaction Usuario
    UsuarioId*
    UsuarioNombre!
    UsuarioTelefono?      // admite NULL en BD
```
Con las tools: `add_transaction_attribute` con `isNullable: true` (por defecto `false`).

### Fórmula de atributo
Un atributo con `Formula` es virtual: se calcula al leerlo, es de solo lectura y no se guarda en BD salvo que tenga `Redundant = 'True'`. No se le puede asignar valor ni usar una regla `Assign` sobre el mismo atributo.
```
Transaction Factura
    FacturaId*              [ DataType = 'Numeric(10.0)' ]
    FacturaPrecio           [ DataType = 'Numeric(10.2)' ]
    FacturaImpuesto         [ DataType = 'Numeric(3.2)' ]
    FacturaTotal
    [
        DataType = 'Numeric(10.2)',
        Formula = 'FacturaPrecio * (1 + FacturaImpuesto / 100)'
    ]
```
Con las tools: `update_object_property` con `propertyName: "Formula"`.

## Integración con el Stack de BD

Cuando GeneXus genera la base de datos:

1. **Análisis**: Identifica todos los atributos usados en Transactions
2. **Mapeo**: Determina la tabla y columna física para cada atributo
3. **Generación DDL**: Crea las sentencias CREATE TABLE con tipos apropiados
4. **Índices**: Genera índices para llaves primarias y foráneas

## Relación con Dominios

Los dominios actúan como tipos abstractos que encapsulan:
- **Tipo de dato base**: Character, Numeric, Date, etc.
- **Longitud y precisión**: Máximo de caracteres o dígitos
- **Validaciones**: Rangos, formatos, expresión regular
- **Valores permitidos**: Lista de opciones (Values)

Un dominio permite cambiar la implementación de un tipo sin modificar los atributos que lo usan.

## Buenas Prácticas de Modelado

### Normalización

Aplicar principios de normalización:
- Cada atributo representa un hecho atómico sobre la entidad
- Evitar atributos multivalor (usar nivel hijo)
- Evitar dependencias transitivas entre atributos

### Nomenclatura

Usar nombres que reflejen el significado del negocio:
- `ClienteNombre` (no `nombre_cliente` ni `Name`)
- `FacturaTotalMonto` (no `total` a secas)

### Granularidad

Elegir el nivel de detalle adecuado:
- `FechaNacimiento (Date)` vs `Edad (Numeric)` — preferir la fecha
- `NombreCompleto (200)` vs `Nombre (100)` + `Apellido (100)` — preferir separado
