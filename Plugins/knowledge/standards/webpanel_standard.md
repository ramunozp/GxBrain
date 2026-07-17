# WebPanel Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-webpanel-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El Form debe tener controles HTML o Abstract definidos | ERROR | Un WebPanel sin interfaz visual no tiene sentido |
| R2 | Las variables usadas en pantalla deben declararse en Private Section | ERROR | Toda variable debe estar declarada antes de usarse en eventos |
| R3 | Debe existir al menos el evento `Start` para inicializacion | WARNING | El ciclo de vida comienza con Start |
| R4 | Debe existir el evento `Refresh` para recarga de datos | WARNING | Para refrescar la pantalla sin perder estado |
| R5 | Debe existir el evento `Load` para carga inicial de datos | WARNING | Para cargar datos al abrir el panel |
| R6 | Si hay formulario de entrada, debe existir evento `Enter` o `Accept` | WARNING | Para procesar datos ingresados por el usuario |
| R7 | Los botones deben tener evento asignado | ERROR | Accion de usuario sin handler no tiene efecto |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta el evento Start, agregarlo con inicializacion basica | WebPanel sin Start | Crear `Event Start\n  // Inicializar\nEndEvent` |
| C2 | Si una variable en el Form no esta declarada, crearla en Private Section | Control sin variable | Agregar `&varName (VARCHAR(100))` en Variables |
| C3 | Si faltan eventos Refresh y Load, agregarlos con cuerpo vacio | WebPanel sin Refresh o Load | Crear eventos con comentario `// TODO: implementar` |

## Referencias
- Subagente: `gx-webpanel-expert`
- RAG relacionado: `knowledge/rag/RAG.md` (seccion WebPanel)
- Chameleon: ch-gx-grid, ch-tab, ch-dialog, ch-sidebar, ch-alert
- Constitution: `knowledge/constitution.md`
