# Event Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-event-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | WebPanel y Transaction deben tener evento Start | ERROR | Ciclo de vida comienza con Start |
| R2 | WebPanel debe tener eventos Refresh y Load | WARNING | Para recarga y carga de datos |
| R3 | Botones en el Form deben tener evento asignado | ERROR | Accion de usuario sin handler |
| R4 | Eventos sin contenido son permitidos pero deben tener comentario TODO | WARNING | Eventos vacios sin documentar |
| R5 | Transaction debe tener eventos Accept y Cancel | WARNING | Para guardar y cancelar operaciones |
| R6 | Panel (Mobile) debe tener ClientStart | WARNING | Inicializacion de variables de sesion |
| R7 | Todo evento debe abrir con `Event <name>` y cerrar con `EndEvent` | ERROR | Sintaxis de bloque de evento obligatoria |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta Start, agregarlo con cuerpo vacio y comentario | WebPanel/Transaction sin Start | Crear `Event Start\n  // Inicializar\nEndEvent` |
| C2 | Si falta Refresh o Load, agregarlos con cuerpo vacio | WebPanel sin Refresh/Load | Crear eventos con `// TODO: implementar` |
| C3 | Si falta ClientStart, agregarlo en Panel | Panel sin ClientStart | Crear `Event ClientStart\n  // Inicializacion\nEndEvent` |
| C4 | Si se inserta codigo en `part=events` sin wrappear en `Event ... EndEvent`, wrappearlo | UPDATE_SOURCE events sin bloques Event/EndEvent | Envolver en `Event Start\n  <codigo>\nEndEvent` |

## Referencias
- Subagente: `gx-event-expert`
- RAG relacionado: `knowledge/skill/genexus-events.md`
- Constitution: `knowledge/constitution.md`
