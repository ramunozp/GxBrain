# Stencil Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-stencil-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El Stencil debe ser un control visual reutilizable con interfaz definida | ERROR | Sin UI no es un Stencil |
| R2 | El disenno debe ser responsivo (adaptarse a mobile/tablet/desktop) | WARNING | Usar unidades relativas y media queries |
| R3 | Las propiedades expuestas deben tener tipo definido | ERROR | Propiedades sin tipo no son vinculables desde el IDE |
| R4 | El encapsulamiento debe mantenerse (no acceder al host directamente) | WARNING | El Stencil no debe depender del WebPanel padre |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si faltan breakpoints responsivos, agregar media queries basicas | Stencil sin responsividad | Agregar `@media (max-width: 768px)` con layout adaptativo |
| C2 | Si una propiedad no tiene tipo, asignar `VARCHAR(100)` como default | Propiedad sin tipo | Asignar tipo VARCHAR(100) y loguear la correccion |

## Referencias
- Subagente: `gx-stencil-expert`
- RAG relacionado: Proximamente
- Chameleon: stencil.config.ts, decoradores @Prop, @Event, @State
- Constitution: `knowledge/constitution.md`
