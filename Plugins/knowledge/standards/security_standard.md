# Security Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-security-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Procedure con datos sensibles debe tener `[SecurityLevel(Authorization)]` | ERROR | Sin seguridad, datos expuestos |
| R2 | API Objects deben tener `[SecurityPermission]` definido | ERROR | Cada endpoint debe declarar permiso |
| R3 | WebPanels de administracion deben requerir autenticacion | WARNING | Paneles internos sin login |
| R4 | `[SecurityLevel(None)]` solo para endpoints publicos | WARNING | No abrir endpoints internos sin autenticacion |
| R5 | Roles GAM deben estar documentados en el objeto | INFO | Trazabilidad de permisos por rol |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si un Procedure modifica datos y no tiene SecurityLevel, agregar nivel Authentication | Procedure sin seguridad | Agregar `[SecurityLevel(Authentication)]` |
| C2 | Si un API Object no tiene SecurityPermission, agregar permiso basado en nombre | API sin permiso | Agregar `[SecurityPermission("READ_<NOMBRE>")]` |

## Referencias
- Subagente: `gx-security-expert`
- RAG relacionado: `knowledge/rag/genexus-api-rag.md`
- Constitution: `knowledge/constitution.md`
