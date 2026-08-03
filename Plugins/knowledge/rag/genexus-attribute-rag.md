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

1. **Atributos Base**: Definidos explícitamente por el desarrollador
   ```geneexus
   Attribute ClienteNombre (100)
   ```

2. **Atributos Derivados**: Calculados a partir de otros atributos
   ```geneexus
   Attribute Edad (Numeric)  // Calculado desde FechaNacimiento
   ```

3. **Atributos de Sistema**: Creados automáticamente por GeneXus
   - GxId, GxTimestamp, GxUser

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
En una Transaction, la PK se marca con `*` en el atributo:
```
Transaction Cliente
    ClienteId *           // ← PK
    ClienteNombre
    ClienteActivo
```

Atributos compuestos (PK de múltiples columnas):
```
Transaction Entrega
    EntrId *              // PK compuesta
    EmpresaTenantId *     // PK compuesta
    EntrDireccion
```

### FK — Foreign Key
GeneXus infiere la FK por **convención de nombres**: si un atributo se llama igual que la PK de otra Transaction, automáticamente es FK:
```
Transaction Venta
    VentaId *
    ClienteId             // FK → Transaction Cliente (porque ClienteId es PK de Cliente)
    VentaFecha
    VentaTotal
```

### Nullable
Por defecto, los atributos de Transaction **no son nullable** (NOT NULL en BD). Para permitir nulos, usar la regla `NullAllowed`:
```
Rules
    NullAllowed(VentaTotal);  // VentaTotal ahora acepta NULL en BD
```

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
