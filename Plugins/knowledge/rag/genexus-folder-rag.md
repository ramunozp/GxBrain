<!-- creado por RAMP -->
# Folder RAG — GeneXus

## Definición
Un `Folder` es un contenedor jerárquico simple para organizar objetos dentro de un Módulo. No da encapsulación ni control de visibilidad (eso lo hace el Module).

## Reglas
- Puede contener objetos y otros folders; **no puede contener módulos**.
- Puede colgar de un módulo (incluido el Root Module) o de otro folder.
- Los objetos `File` no pueden definirse bajo un folder, solo bajo un módulo.
- Un folder puede convertirse en Module (y viceversa) en el árbol de la KB.

## Herramienta
`move_object_to_folder` mueve un objeto a un folder o módulo de destino.

## Nota
No se verificó un límite de profundidad; la regla "máximo 3 niveles" de versiones anteriores de este documento no tiene fuente.

## Fuente
Nexa `object-folder.md`.
