# Trigger Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-trigger-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Trigger BeforeInsert debe establecer valores por defecto | WARNING | Fechas de creacion, estados iniciales |
| R2 | Trigger BeforeUpdate debe actualizar fecha de modificacion | WARNING | Auditoria de cambios |
| R3 | Trigger AfterInsert/AfterUpdate no debe modificar el mismo registro | ERROR | Riesgo de recursion infinita |
| R4 | Los triggers no deben contener logica de negocio pesada | WARNING | Logica pesada debe ir en Procedure |
| R5 | Trigger BeforeDelete debe validar integridad referencial | WARNING | Verificar que no haya dependencias antes de eliminar |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si BeforeInsert no tiene &FechaCreacion, agregarla | Trigger sin fecha | Agregar `&FechaCreacion = now()` |
| C2 | Si BeforeUpdate no tiene &FechaModificacion, agregarla | Trigger sin fecha | Agregar `&FechaModificacion = now()` |

## Referencias
- Subagente: `gx-trigger-expert`
- RAG relacionado: `knowledge/skill/genexus-triggers.md`
- Constitution: `knowledge/constitution.md`
