# API Object Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-apiobject-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El API Object debe tener al menos un metodo HTTP definido | ERROR | Sin metodos no expone funcionalidad |
| R2 | Debe tener definido el path base (`[RestPath]`) | ERROR | Sin path no se puede consumir |
| R3 | Cada metodo debe declarar `&RestCode` para codigos HTTP | WARNING | Sin RestCode no hay respuesta HTTP correcta |
| R4 | Los metodos POST/PUT deben validar entrada con Rules | WARNING |Operaciones de escritura sin validacion son riesgosas |
| R5 | Debe incluir `[Description]` para documentacion OpenAPI | INFO | Documentacion automatica del API |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta `&RestCode`, agregarlo con valor 200 por defecto | Metodo sin RestCode | Agregar `&RestCode = 200` antes del Return |
| C2 | Si falta `[Description]`, generarla desde el nombre del metodo | Metodo sin Description | Agregar `[Description("...")]` con nombre del metodo |

## Referencias
- Subagente: `gx-apiobject-expert`
- RAG relacionado: `knowledge/rag/genexus-api-rag.md`
- Constitution: `knowledge/constitution.md`
