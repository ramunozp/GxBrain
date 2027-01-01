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
Los objetos nuevos se crean directamente en su módulo o folder con `module`/`folder` de `create_object`; `move_object_to_folder` mueve solo objetos que ya existían.

## Nota
No hay fuente oficial para un límite de profundidad de carpetas; no lo trates como regla.

## Fuente
Fuente: documentación oficial de GeneXus.
