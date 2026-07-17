# SDT Standard — GeneXus

> Skill de validación técnica para el subagente `gx-sdt-expert`
> Basado en el runtime real de DotNetClasses (GxUserType)
> Fase Red = validación IDE | Fase Green = auto-corrección IA

---

## Rojo — Red Phase (Validación Estructural)

| # | Regla | Severidad | Descripción |
|---|-------|-----------|-------------|
| R1 | Las colecciones (Items Collection) no deben estar vacías | WARNING | Una colección sin miembros sugiere diseño incompleto |
| R2 | Cada SDT debe tener al menos un miembro (Item) | ERROR | SDT sin miembros no tiene utilidad funcional |
| R3 | Los tipos de datos de los Items deben ser explícitos | ERROR | No usar tipo implícito; definir `VarChar`, `Numeric`, `Date`, etc. |
| R4 | Los nombres de Items deben ser PascalCase sin prefijos | WARNING | `NombreCliente`, no `&nombreCliente` ni `nombre_cliente` |
| R5 | Si es colección, se recomienda tener un miembro identificador | CONVENTION | Facilita identificar elementos individualmente. No obligatorio si no aplica al diseño |
| R6 | SDT usa `GxUserType` como clase base en el runtime DotNetClasses | INFO | El runtime .NET genera `GxUserType` como clase base para todo SDT serializable |
| R7 | Los Items de tipo `Collection` deben tener SDT hijo definido | ERROR | `Collection` sin tipo SDT referenciado no puede serializarse ni usarse correctamente |

## Verde — Green Phase (Auto-Corrección Semántica)

| # | Regla de Corrección | Disparador | Acción |
|---|--------------------|------------|--------|
| C1 | Si una colección está vacía, reportar y solicitar al usuario que defina los miembros | Colección sin items | Emitir WARNING y preguntar al usuario qué miembros debe tener la colección; no agregar miembros ficticios |
| C2 | Si un Item no tiene tipo definido, asignar `VarChar(50)` por defecto | Item sin tipo | Asignar `VarChar(50)` y registrar en log del agente |
| C3 | Si un Item se llama `Id` y no tiene tipo, asignar `Numeric(4.0)` | Item `Id` sin tipo | Asignar `Numeric(4.0)` por convención estándar |

## Referencias
- Subagente: `gx-sdt-expert`
- RAG relacionado: `knowledge/rag/genexus-sdt-rag.md`
- Runtime: DotNetClasses (GxUserType)
