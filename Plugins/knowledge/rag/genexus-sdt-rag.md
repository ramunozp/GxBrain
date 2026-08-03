<!-- creado por RAMP -->
# SDT RAG — GeneXus

## Definición
Un SDT (Structured Data Type) agrupa miembros y colecciones en estructuras compuestas reutilizables.

## Ejemplo estructural
```
SDT ClienteDto
{
    ClienteId (Numeric)
    ClienteNombre (VarChar(100))
    ClienteActivo (Boolean)
    ClienteFechaAlta (DateTime)
}
```

### Con colección anidada (multi-nivel)
```
SDT FacturaDto
{
    FacturaId (Numeric)
    FacturaFecha (DateTime)
    ClienteNombre (VarChar(100))
    Lineas (Collection of FacturaLineaDto)    // colección de SDT anidado
}

SDT FacturaLineaDto
{
    ProductoId (Numeric)
    Cantidad (Numeric)
    PrecioUnitario (Numeric)
}
```

### Uso en código GeneXus
```
&cliente = new()                              // instanciar
&cliente.ClienteId = 1
&cliente.ClienteNombre = 'Juan Pérez'
&clientes.Add(&cliente)                       // agregar a colección
```

## Sintaxis
```genexus
SDT <name>
{
    <members>
}
```

## Propiedades de miembros
- `DataType`: Tipo del miembro (obligatorio). Puede ser primitivo (VarChar, Numeric, Date, DateTime, Boolean), basado en Domain, o basado en otro SDT (anidado)
- `Collection`: `true` si es colección
- `Length`, `Decimals`: Para tipos string/numeric

## Restricciones de creación programática (SDK)
- Un SDT **no puede guardarse sin al menos un ítem** en su estructura. El SDK rechaza `Save()` si `SDTStructure` está vacío.
- Patrón correcto: agregar al menos un ítem antes de `Save()`: `sdt.SDTStructure.Root.AddItem("NombreItem", eDBType.VARCHAR, 50);`
- Alternativa con objeto: `var item = new SDTItem(sdt.SDTStructure); item.Name = "X"; item.Type = eDBType.VARCHAR; item.Length = 50; sdt.SDTStructure.Root.AddItem(item);`
- Item basado en otro SDT (anidado): `var item = new SDTItem(sdt.SDTStructure); item.Name = "X"; item.Type = eDBType.GX_SDT; DataType.ParseInto(model, "NombreSDT", item); sdt.SDTStructure.Root.AddItem(item);`

## Uso programático de SDT en código GeneXus

### Patrón canónico para agregar items a una colección SDT

Este patrón es siempre igual. Es el ÚNICO ejemplo correcto de este documento:
todos los errores comunes de abajo se corrigen aplicando este patrón.

```genexus
// ✅ CORRECTO — patrón canónico
&Message = new()
&Message.Id = !"MSG-001"
&Message.Type = MessageTypes.Info
&Message.Description = &valor
&Messages.Add(&Message)   // ← NUNCA omitir este paso
```

**Reglas:**
1. `new()` crea la instancia del SDT
2. Asignar TODAS las propiedades del SDT (según su definición real en la KB) antes de `.Add()` — NUNCA omitir propiedades
3. `.Add()` agrega el item a la colección — **omitirlo causa error de validación en GeneXus**
4. El ejemplo usa el SDT `Messages` (3 propiedades): `Id` es `VarChar(128)` con prefijo `!`, `Type` está basado en el dominio enumerado `MessageTypes` (`Error`, `Warning`, `Info`, `Debug` — nunca un string), `Description` es `VarChar(256)`. Con otro SDT, asignar todas las propiedades de SU definición, respetando dominios

### Error común: omitir propiedades del SDT

```genexus
// ❌ INCORRECTO — solo asigna Description; faltan Id y Type
&Message = new()
&Message.Description = &valor
&Messages.Add(&Message)
```

No asignar TODAS las propiedades del SDT es un error, aunque el código compile.
Corrección: aplicar el patrón canónico (todas las propiedades de la definición real antes de `.Add()`).

### Error común: omitir `.Add()`

```genexus
// ❌ INCORRECTO — asigna todas las propiedades pero olvida .Add()
&Message = new()
&Message.Id = !"MSG-001"
&Message.Type = MessageTypes.Info
&Message.Description = &valor
// &Messages.Add(&Message) ← faltó!
```

Corrección: aplicar el patrón canónico (incluye el `.Add()` final).

### Error común: asignación directa en vez de new()

```genexus
// ❌ INCORRECTO — asignación directa a la colección, sin new() ni .Add()
&Messages = &valor
```

Corrección: aplicar el patrón canónico (`new()` + todas las propiedades + `.Add()`).

## Referencias
- Fuente oficial: `nexa/references/object-structured-data-type.md`
- Skill TDD: `skills-templates/skills/sdt_standard.md`
