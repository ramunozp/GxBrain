# WorkWith Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-workwith-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El patron WorkWith debe tener al menos un nodo List y Detail | ERROR | La instanciacion minima requiere List + Detail |
| R2 | La transaccion base del WorkWith debe existir en la KB | ERROR | No se puede instanciar WorkWith sobre una TRN inexistente |
| R3 | El nodo List debe tener un grid con atributos de la TRN base | WARNING | El listado debe mostrar campos relevantes de la entidad |
| R4 | El nodo Detail debe tener formulario de edicion de la TRN | WARNING | El detalle debe permitir editar los atributos principales |
| R5 | Los nodos Section deben estar asociados a niveles de la TRN | WARNING | Cada Section debe mapear a un nivel de la transaccion |
| R6 | No deben existir nodos huerfanos sin relacion con la TRN base | WARNING | Todo nodo debe estar vinculado a la estructura |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si no existe nodo List, instanciar nodo List basico sobre la TRN base | WorkWith sin List | Crear nodo List con grid basico de atributos de la TRN |
| C2 | Si no existe nodo Detail, instanciar nodo Detail con formulario de edicion | WorkWith sin Detail | Crear nodo Detail con campos editables de la TRN |
| C3 | Si faltan nodos Section, crearlos a partir de los niveles de la TRN | WorkWith con niveles sin Section | Crear un Section por cada nivel hijo de la TRN |

## Referencias
- Subagente: `gx-workwith-expert`
- RAG relacionado: Proximamente
- Constitution: `knowledge/constitution.md`
