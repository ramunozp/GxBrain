<!-- creado por RAMP -->
# ExternalObject RAG — GeneXus

## Definición
Un `External Object` (EO) es un envoltorio que expone funcionalidad implementada fuera de la KB (librerías .NET, Java, APIs nativas) para usarla como cualquier objeto GeneXus.

## Modelo (regiones)
- **GenericTypes**: tipos genéricos reutilizables por las firmas (`ValidTypes`, `AllowCollection`, `DefaultType`).
- **ExternalProperties**: miembros de lectura/escritura (`PropertyType`: Read, Write, ReadWrite; `IsStatic`; `Type`).
- **ExternalMethods**: operaciones (`Type` de retorno, `IsStatic`, parámetros con `AccessType` In/Out/InOut y `Type`).
- **ExternalEvents**: notificaciones que levanta el componente externo.

## Mapeo nativo
Cada miembro puede declarar el nombre/tipo externo por plataforma: `NetFrameworkExternalName/Type`, `NetExternalName/Type`, `JavaExternalName/Type`.

## Reglas
- Propiedades para estado liviano; métodos para operaciones con efectos o validación.
- Mantener estables los nombres de tipos genéricos (las firmas dependen de ellos).
- Los tipos expuestos deben ser compatibles con tipos de datos GeneXus.
- Herramienta: `add_external_method` agrega un método a un External Object.

## Fuente
Fuente: documentación oficial de GeneXus.
