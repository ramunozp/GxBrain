# Panel Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-panel-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El layout UI debe tener componentes de interfaz definidos | ERROR | Panel sin layout no tiene utilidad en mobile/Angular |
| R2 | El layout debe ser responsivo (adaptarse a mobile/tablet/desktop) | WARNING | Usar unidades relativas, no pixeles fijos |
| R3 | El evento `ClientStart` debe inicializar variables de sesion | WARNING | Punto de entrada para logica de inicializacion |
| R4 | Las llamadas asincronas deben usar `call` con manejo de callback | WARNING | Llamadas a servicios deben manejarse con continuacion |
| R5 | Las llamadas sincronas deben evitarse en eventos de UI | WARNING | Preferir async para no bloquear la interfaz |
| R6 | Los paneles de tipo WorkWith deben heredar la transaccion base | ERROR | Coherencia con el patron WorkWith |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta `ClientStart`, agregar evento con inicializacion basica | Panel sin ClientStart | Crear `Event ClientStart\n  // Inicializacion\nEndEvent` |
| C2 | Si una llamada asincrona no tiene callback, agregar manejo de respuesta | `call` sin continuacion | Agregar bloque de callback con manejo de errores |

## Referencias
- Subagente: `gx-panel-expert`
- RAG relacionado: `knowledge/rag/genexus-api-rag.md`
- Constitution: `knowledge/constitution.md`
