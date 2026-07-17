# REST — Estructura en GeneXus 18

## Definición
GeneXus 18 expone Procedures como servicios REST usando anotaciones declarativas. Existen tres modalidades: Procedure REST, API Object y WebPanel REST.

## Modalidad 1: Procedure con anotaciones REST

```genexus
Procedure ObtenerCliente
    [RestPath("/api/v1/clientes/{&pId}")]
    [RestMethod(GET)]
    [Description("Obtiene un cliente por ID")]

    Parm(
        in:  &pId      (Numeric(10)),
        out: &oCliente (ClienteSDT)
        );

    // Código
    &oCliente.Id     = &pId
    &oCliente.Nombre = ClienteNombre
    &RestCode        = 200
```

### Anotaciones disponibles

| Anotación | Uso |
|-----------|-----|
| `[RestPath("...")]` | Ruta URL del endpoint (soporta `{&variable}`) |
| `[RestMethod(GET\|POST\|PUT\|DELETE\|PATCH)]` | Método HTTP |
| `[Description("...")]` | Descripción para OpenAPI |
| `[SecurityLevel(Authentication)]` | Nivel de seguridad |
| `[SecurityPermission("PERM")]` | Permiso GAM requerido |

### Variable `&RestCode`
- Permite retornar el código HTTP de respuesta (200, 201, 400, 404, 500, etc.)
- Si no se asigna, GeneXus usa 200 por defecto para GET y 201 para POST

## Modalidad 2: API Object

Objeto nativo REST de GeneXus. Agrupa varios métodos en un solo objeto:

```genexus
APIObject ClientesAPI
    [RestPath("/api/v1/clientes")]

    GET:
        [Description("Lista todos los clientes")]
        // código

    POST:
        [Description("Crea un cliente nuevo")]
        // código
```

**Parts SDK**: Similar a Procedure (SourcePart, RulesPart, VariablesPart)

## Modalidad 3: WebPanel REST (exponer como API)

Un WebPanel puede exponerse como REST activando la propiedad `Call Protocol = HTTP` y usando `&RestCode`:

```genexus
Event 'GetData'
    // Leer datos y serializar a JSON
    &json = &sdtDatos.ToJson()
    &RestCode = 200
EndEvent
```

## Parts SDK por modalidad

| Modalidad | Parts |
|-----------|-------|
| Procedure REST | SourcePart, RulesPart, VariablesPart |
| API Object | SourcePart, RulesPart, VariablesPart |
| WebPanel REST | EventsPart, RulesPart, VariablesPart, WebFormPart |

## Reglas estructurales
- `[RestPath]` es obligatorio para exponer como REST
- `{&variable}` en el path debe tener el mismo nombre que el parámetro en `Parm()`
- `&RestCode` controla el código HTTP de respuesta
- Los SDT de respuesta se serializan automáticamente a JSON

## Referencias
- Standard: `knowledge/standards/rest_standard.md`
- Skill: `knowledge/skill/genexus-api.md`
- RAG: `knowledge/rag/genexus-api-rag.md`
