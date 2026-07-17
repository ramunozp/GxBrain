# Agent Standard — GeneXus

> Skill de validación técnica para el subagente `gx-agent-expert`
> Fase Red = validación IDE | Fase Green = auto-corrección IA
> **NOTA**: El objeto Agent está disponible desde GeneXus 19. Este standard se aplica solo en contextos GX19+.

---

## Rojo — Red Phase (Validación Estructural)

| # | Regla | Severidad | Descripción |
|---|-------|-----------|-------------|
| R1 | El Agent debe tener un prompt definido | ERROR | Sin prompt no hay comportamiento del agente |
| R2 | Las herramientas referenciadas deben existir en la KB | ERROR | Toda Tool referenciada debe ser un objeto válido y accesible |
| R3 | Debe tener un nombre descriptivo de su propósito | WARNING | El nombre debe reflejar la función del agente, no ser genérico |
| R4 | Disponible solo desde GeneXus 19 en adelante | INFO | Objeto no disponible en GeneXus 18; verificar versión del entorno |

## Verde — Green Phase (Auto-Corrección Semántica)

| # | Regla de Corrección | Disparador | Acción |
|---|--------------------|------------|--------|
| C1 | Si falta prompt, solicitar al usuario definición del comportamiento | Agent sin prompt | Pedir al usuario que describa qué debe hacer el agente |
| C2 | Si hay Tools referenciadas que no existen, reportarlas como error | Tool no encontrada en KB | Listar las tools inexistentes y sugerir crearlas o corregir el nombre |
| C3 | Si el nombre es genérico (Agent1, MiAgente, etc.), sugerir nombre descriptivo | Nombre no descriptivo | Proponer nombre basado en el propósito del prompt (ej: `AgenteAtencionCliente`) |

## Referencias
- Subagente: `gx-agent-expert`
- Aplica solo a: GeneXus 19+
