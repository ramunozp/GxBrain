<!-- creado por RAMP -->
# Modules & Folders RAG — GeneXus

## Definición
Módulos encapsulan objetos con control de visibilidad. Carpetas organizan sin encapsulamiento.

## Jerarquía de Módulos y Carpetas — Reglas estrictas
- Un **Módulo** siempre tiene otro **Módulo** como padre. Nunca puede tener una Carpeta como padre.
- La cadena de padres de cualquier Módulo siempre llega al **Root Module** pasando exclusivamente por Módulos.
- Una **Carpeta** puede colgar de un Módulo, pero un Módulo **nunca** puede colgar de una Carpeta.
- Estructura válida: `Root Module → Módulo → Módulo → Carpeta → Carpeta`
- Estructura **inválida**: `Root Module → Módulo → Carpeta → Módulo` ← el último Módulo no puede tener Carpeta como padre

## Restricciones de creación programática (SDK)
- Al crear un Módulo se debe asignar su módulo padre (`mod.Module = parentModule`) antes de `Save()`.
- Si no se asigna padre, el módulo queda "colgando" y el SDK puede rechazarlo o colocarlo en una posición inválida.
- Para obtener el Root Module: `Module.GetRoot(model)` o `model.RootModule`.
- Para crear bajo root: `mod.Module = Module.GetRoot(model); mod.Save();`

## Buenas prácticas
- Módulo debe existir antes de asignar objetos a él
- Carpetas jerárquicas, máx 3 niveles
- No crear módulos duplicados

## Referencias
- Skills TDD: `module_standard.md`, `folder_standard.md`
