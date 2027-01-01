<!-- creado por RAMP -->
# BPD RAG — GeneXus

## Definición
Un `Business Process Diagram` (BPD) modela un flujo de negocio con notación **BPMN 2.0**: eventos, tareas, gateways y conectores.

## Elementos
- `StartEvent` (entrada), `EndEvent` (salida), `IntermediateEvent`.
- `Task`: unidad de trabajo (de usuario, script o agente).
- `Gateway`: control de flujo condicional.
- `Connector`: flujo entre elementos, con `from`/`to` y, si aplica, una condición.
- Las tareas de interacción con el sistema pueden referenciar objetos (Transaction, WebPanel, Procedure, Agent) con nombre calificado y parámetros relevantes.

## Reglas
- Debe haber inicio y fin; los conectores unen elementos existentes y no deben quedar nodos huérfanos.
- Verificar que todos los objetos referenciados existen antes de crear el diagrama.
- En la definición de parámetros relevantes, el tipo va en MAYÚSCULAS y el nombre/accessor sin `&`.
- Los BPD pueden incluirse en un Deployment Unit.

## Fuente
Fuente: documentación oficial de GeneXus. (el formato de serialización JSON del diagrama está allí; no se replica).
