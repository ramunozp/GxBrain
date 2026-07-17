# Theme Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-theme-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El Theme debe tener clases CSS definidas para los controles base | ERROR | Sin estilos base la aplicacion se ve sin formato |
| R2 | Las variables de diseno deben tener valores por defecto | WARNING | Variables sin fallback rompen el diseno responsivo |
| R3 | Los breakpoints responsivos deben estar definidos | WARNING | Al menos breakpoint para mobile y desktop |
| R4 | La paleta de colores debe tener contraste suficiente | INFO | Accesibilidad minima para usuarios |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si faltan breakpoints, agregar los estandar (768px, 1024px) | Theme sin responsividad | Agregar `@media (max-width: 768px)` y `(max-width: 1024px)` |

## Referencias
- Subagente: `gx-theme-expert`
- Constitution: `knowledge/constitution.md`
