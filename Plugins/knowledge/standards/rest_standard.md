# REST Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-rest-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Procedure REST debe tener `[RestPath("/api/...")]` definido | ERROR | Sin path no es accesible como servicio |
| R2 | Debe declarar `&RestCode` para codigos de estado HTTP | ERROR | Sin RestCode la respuesta no tiene codigo HTTP |
| R3 | Debe tener `[Description("...")]` para OpenAPI | WARNING | Documentacion del endpoint |
| R4 | Los codigos HTTP deben ser semanticamente correctos | WARNING | 200 para exito, 201 para creacion, 400 para error, 404 no encontrado |
| R5 | Los metodos POST deben retornar 201 (Created) | WARNING | Recurso creado debe usar codigo 201 |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta `&RestCode`, agregar 200 por defecto y loguear warning | Metodo sin RestCode | Agregar `&RestCode = 200` |
| C2 | Si falta `[RestPath]`, generarlo desde el nombre del Procedure | Procedure sin path | Agregar `[RestPath("/api/v1/<nombre>")]` |
| C3 | Si falta `[Description]`, generarla desde el nombre | Sin Description | Agregar `[Description("<nombre>")]` |

## Referencias
- Subagente: `gx-rest-expert`
- RAG relacionado: `knowledge/rag/genexus-api-rag.md`
- Constitution: `knowledge/constitution.md`
