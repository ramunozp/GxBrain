# WebComponent Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-webcomponent-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El WebComponent debe tener parametros `in:` o `out:` definidos | ERROR | Sin parametros no hay interfaz de comunicacion |
| R2 | Los parametros de salida deben tener tipo explicito | ERROR | `out: &variable (Tipo)` no `out: &variable` |
| R3 | Debe tener al menos el evento `Start` | WARNING | Ciclo de vida: Start es el punto de entrada |
| R4 | No debe acceder al host directamente (desacoplamiento) | WARNING | El componente no debe depender del WebPanel padre |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta evento Start, agregarlo con inicializacion basica | WebComponent sin Start | Crear `Event Start\n  // Inicializar\nEndEvent` |
| C2 | Si un parametro no tiene tipo, asignar VARCHAR(100) | Parametro sin tipo | Agregar tipo VARCHAR(100) por defecto |

## Referencias
- Subagente: `gx-webcomponent-expert`
- RAG relacionado: `knowledge/rag/genexus-webcomponent-rag.md`
- Constitution: `knowledge/constitution.md`
