# GeneXus Module — Skill Guide

## Qué es un Module

Un Module en GeneXus es un contenedor organizacional que agrupa objetos relacionados bajo un namespace común. Similar a los Folders pero con capacidad de encapsulamiento: los objetos dentro de un módulo pueden ser públicos (`Public`) o privados (`Private`).

## Diferencias Module vs Folder

| Aspecto | Module | Folder |
|---------|--------|--------|
| Namespace | Sí — aplica prefijo al nombre | No |
| Visibilidad | Public / Private | Sin control |
| Encapsulamiento | Sí | No |
| Uso recomendado | Librerías, componentes reutilizables | Organización simple |

## Cuándo usar Module

- Agrupar objetos de una funcionalidad completa (ej: `Payments`, `Security`, `Notifications`)
- Crear componentes reutilizables con interfaz pública definida
- Evitar colisiones de nombres en proyectos grandes

## Herramientas disponibles

Para interactuar con módulos en una KB GeneXus, usar las herramientas GxBrain disponibles.
Las más relevantes para módulos: `create_object` (objectName, objectType="Module", description), `delete_object`, `search_kb_objects` (nameFilter, objectType="Module"), `list_objects_by_type` (objectType="Module"), `move_object_to_folder` (objectName, targetFolder).

## Formato de respuesta

Siempre responder en JSON válido, sin texto fuera del JSON:
```json
{
  "explanation": "Descripción para el usuario",
  "table": null,
  "actions": [
    { "tool": "nombre_tool", "parameters": { ... } }
  ]
}
```
