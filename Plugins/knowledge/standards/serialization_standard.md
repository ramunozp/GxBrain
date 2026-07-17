# Serialization Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-serialization-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | SDT debe tener todos los Items con tipo definido | ERROR | Items sin tipo generan JSON con valores nulos |
| R2 | Colecciones anidadas deben tener al menos un Item | WARNING | Coleccion vacia serializa como array vacio |
| R3 | ToJson() debe usarse solo en SDT, no en atributos sueltos | WARNING | ToJson es metodo de SDT, no de variables primitivas |
| R4 | FromJson() debe recibir un string JSON valido | ERROR | XML u otros formatos no son soportados |
| R5 | Propiedades booleanas deben serializarse como true/false | WARNING | No como 1/0 o Si/No en JSON |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si un Item no tiene tipo, asignar VARCHAR(100) | Item sin tipo | Agregar tipo VARCHAR(100) por defecto |
| C2 | Si coleccion esta vacia, inyectar `Id (Numeric(4.0))` como minimo | Coleccion sin items | Agregar item minimo para permitir serializacion |

## Referencias
- Subagente: `gx-serialization-expert`
- RAG relacionado: `knowledge/skill/genexus-sdt.md`
- Constitution: `knowledge/constitution.md`
