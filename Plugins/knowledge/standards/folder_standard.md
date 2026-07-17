# Folder Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-folder-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | La carpeta debe tener un nombre descriptivo | ERROR | Nombres como `Carpeta1` no son aceptables |
| R2 | La profundidad maxima de carpetas es 3 niveles | WARNING | Mas alla complica la navegacion |
| R3 | La carpeta debe pertenecer a un modulo | WARNING | Carpeta sin modulo queda fuera de la jerarquia |
| R4 | No puede contener modulos, solo objetos y subcarpetas | ERROR | Folder no encapsula modulos |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si la carpeta no tiene nombre descriptivo, sugerir nombre basado en los objetos que contiene | Nombre generico | Renombrar segun el contenido |

## Referencias
- Subagente: `gx-folder-expert`
- Constitution: `knowledge/constitution.md`
