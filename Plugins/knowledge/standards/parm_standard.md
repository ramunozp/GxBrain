# Parm Standard — GeneXus

> Skill de validación técnica para el subagente `gx-parm-expert`
> Fase Red = validación IDE | Fase Green = auto-corrección IA

---

## Rojo — Red Phase (Validación Estructural)

| # | Regla | Severidad | Descripción |
|---|-------|-----------|-------------|
| R1 | `Parm()` debe usar formato multilinea con tab | ERROR | No `parm(in:&x out:&y)` sino un parámetro por línea con tab |
| R2 | Cada parámetro debe especificar dirección (`in:/out:/inout:`) | ERROR | `in: &nombre` no `&nombre` sin dirección |
| R3 | Los nombres deben usar prefijos convencionales: `&p` (in), `&o` (out), `&io` (inout) | ERROR | Convención de equipo: `&pNombre`, `&oResultado`, `&ioContador`. Facilita lectura y mantenimiento |
| R4 | Los tipos de datos deben ser explícitos en cada parámetro | ERROR | `in: &id (Numeric(10))` no `in: &id` sin tipo |
| R5 | Preferir máximo 7 parámetros por Procedure | CONVENTION | Más de 7 complica la interfaz; considerar agrupar en SDT. No es límite del compilador |
| R6 | `);` debe ir en línea aparte con un tab | WARNING | Formato de cierre estándar para legibilidad |

## Verde — Green Phase (Auto-Corrección Semántica)

| # | Regla de Corrección | Disparador | Acción |
|---|--------------------|------------|--------|
| C1 | Si `Parm()` está en una línea, expandir a multilinea | `Parm(in:&x out:&y);` | Expandir a multilinea con tabs y comentarios alineados |
| C2 | Si un parámetro no tiene prefijo convencional, aplicarlo | `in: &nombre` sin prefijo | Renombrar a `&pNombre` si es entrada, `&oNombre` si es salida |
| C3 | Si un parámetro no tiene tipo, asignar `VarChar(100)` por defecto | Parámetro sin tipo | Agregar `(VarChar(100))` y registrar en log del agente |

## Referencias
- Subagente: `gx-parm-expert`
- RAG relacionado: `knowledge/rag/genexus-parm-rag.md`
- Skill relacionado: `knowledge/skill/genexus-procedures.md`
