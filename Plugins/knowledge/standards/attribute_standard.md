# Attribute Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-attribute-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El atributo debe heredar de un dominio existente o definir tipo explicito | ERROR | No se permiten atributos sin tipo base ni dominio |
| R2 | La herencia de dominio debe ser explicita y el dominio debe existir en la KB | ERROR | No referenciar dominios que no existen |
| R3 | La descripcion debe seguir el estandar de la KB (Espannol, PascalCase) | WARNING | Descripcion clara y en idioma de la KB |
| R4 | La longitud debe ser coherente con el tipo base | ERROR | VARCHAR(40) no puede almacenar un UUID de 36 caracteres |
| R5 | Si es Boolean, debe usarse dominio SiNo o VerdaderoFalso | INFO | Convencion de la KB para campos booleanos |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si el atributo no tiene dominio asignado, inferir tipo por naming | `&Nombre` sin tipo | `Nombre` → VARCHAR(100), `&Id` → Numeric(10), `&Fecha` → Date |
| C2 | Si la longitud es insuficiente para el proposito, ajustarla | VARCHAR(10) para email | Aumentar a VARCHAR(100) con log |
| C3 | Si el atributo es booleano sin dominio SiNo, asignarlo | Boolean sin dominio | Asignar dominio `SiNo` o `VerdaderoFalso` |

## Referencias
- Subagente: `gx-attribute-expert`
- RAG relacionado: `knowledge/rag/genexus-attributes-rag.md`
- Constitution: `knowledge/constitution.md`
