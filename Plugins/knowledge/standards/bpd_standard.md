# Business Process Diagram Standard — GeneXus

> Skill de validación técnica para el subagente `gx-bpd-expert`
> Fase Red = validación IDE | Fase Green = auto-corrección IA

---

## Rojo — Red Phase (Validación Estructural)

| # | Regla | Severidad | Descripción |
|---|-------|-----------|-------------|
| R1 | Debe tener al menos un nodo de inicio (Start) y uno de fin (End) | ERROR | BPMN requiere flujo completo Start→End |
| R2 | Todas las transiciones deben conectar nodos válidos y existentes | ERROR | Toda flecha debe conectar dos nodos existentes; no puede apuntar al vacío |
| R3 | Las tareas deben tener nombre descriptivo | WARNING | Nombres genéricos (Tarea1, Step2) dificultan la comprensión del flujo |
| R4 | No deben existir nodos huérfanos (sin conexión al flujo) | WARNING | Todo nodo debe estar conectado al flujo principal |

## Verde — Green Phase (Auto-Corrección Semántica)

| # | Regla de Corrección | Disparador | Acción |
|---|--------------------|------------|--------|
| C1 | Si falta nodo Start, agregar al inicio del flujo | BPD sin nodo Start | Insertar nodo Start con conexión al primer nodo del flujo |
| C2 | Si hay transiciones con destino inválido, reportarlas | Transición con nodo destino inexistente | Listar transiciones rotas y sugerir conectar al nodo correcto o eliminarlas |
| C3 | Si una tarea tiene nombre genérico, sugerir nombre descriptivo basado en el contexto | Nombre como "Tarea1", "Step2", "Actividad" | Inferir nombre del flujo circundante; proponer nombre en infinitivo (ej: "Validar pago") |
| C4 | Si hay nodos huérfanos, conectarlos al flujo o marcarlos para eliminación | Nodo sin aristas de entrada o salida | Identificar nodo aislado y preguntar al usuario si debe conectarse o eliminarse |

## Referencias
- Subagente: `gx-bpd-expert`
