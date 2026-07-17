<!-- creado por RAMP -->
# MasterPage RAG — GeneXus

## Definición
Layout base para todas las páginas web de la aplicación. Define estructura visual compartida: header, menú, footer y uno o varios `ContentPlaceHolder` donde los WebPanel hijos insertan su contenido.

## Estructura típica
```genexus
MasterPage LayoutPrincipal
    // Event Start: inicializar menú, seguridad global
    Event Start
        &UsuarioNombre = !&Session.Get('NombreUsuario')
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
- El `Event Start` de la MasterPage se ejecuta antes que el del WebPanel hijo
- Los menús y elementos globales se inicializan en la MasterPage (no repetir en cada WebPanel)
- Estilos y scripts globales van en la MasterPage, no en cada página

## Parts SDK
- `SourcePart`: código de lógica (poco común en MasterPage)
- `RulesPart`: reglas de negocio globales
- `VariablesPart`: variables compartidas del layout

## Referencias
- Standard: `knowledge/standards/masterpage_standard.md`
