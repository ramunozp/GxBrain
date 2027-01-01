<!-- creado por RAMP -->
# MasterPage RAG — GeneXus

## Definición
Layout base para todas las páginas web de la aplicación. Define estructura visual compartida: header, menú, footer y uno o varios `ContentPlaceHolder` donde los WebPanel hijos insertan su contenido.

## Estructura típica
Esquema conceptual, no código fuente: los eventos van dentro de un bloque `Event <nombre> ... EndEvent` (src0086 en GX16). Sintaxis de MasterPage no verificada.
```text
MasterPage LayoutPrincipal
    // Event Start: inicializar menú y datos globales
    Event Start
        // inicialización global
    EndEvent

    // WebForm contiene el layout visual:
    // [Header con logo y menú]
    // [ContentPlaceHolder MainContent]  ← aquí va el contenido del WebPanel hijo
    // [Footer con copyright]
```

## Herencia en WebPanel
```genexus
WebPanel ListarClientes
    // Propiedad MasterPage = LayoutPrincipal
    // El contenido del WebPanel se inserta en ContentPlaceHolder MainContent
```

## Reglas clave
- Debe tener al menos un `ContentPlaceHolder`
- Orden de ejecución del `Event Start` respecto del WebPanel hijo: no verificado
- Los menús y elementos globales se inicializan en la MasterPage (no repetir en cada WebPanel)
- Estilos y scripts globales van en la MasterPage, no en cada página

## Partes por MCP
- `SourcePart`: código de lógica (poco común en MasterPage)
- `RulesPart`: reglas de negocio globales
- `EventsPart`: eventos, como `Start`
- `VariablesPart`: variables compartidas del layout
- `WebFormPart`: layout web (`<contentholder>` para los ContentPlaceHolder)

Se crea con `create_masterpage` (plantilla XPZ), no con `create_object`.

