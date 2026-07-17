# DataProvider Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-dataprovider-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | La propiedad Output debe estar definida hacia un SDT o BC | ERROR | El DataProvider debe retornar datos a un tipo estructurado |
| R2 | Las clausulas Where deben usar atributos indexados cuando sea posible | WARNING | Filtros sobre columnas no indexadas degradan performance |
| R3 | No deben existir Group sin una funcion de agregacion asociada | ERROR | GROUP BY requiere Sum, Count, Avg, Max o Min |
| R4 | El nombre del DataProvider debe comenzar con verbo (Load, Get, List) | INFO | Convencion: `LoadClientes`, `GetFacturasActivas` |
| R5 | Las navegaciones en Where deben estar optimizadas | WARNING | Preferir atributos de la tabla base sobre navegaciones profundas |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si Output no esta definido, inferir SDT por nombre del DP | DP `LoadClientes` sin Output | Buscar SDT `ClienteDto` o `ClientesDto` y asignar |
| C2 | Si un Where no usa atributo indexado, loguear advertencia de performance | Filtro por campo no indexado | Agregar comentario `// Performance: considerar indexar [campo]` |
| C3 | Optimizar navegaciones en Where reescribiendo con atributos directos | Where con navegacion profunda | Simplificar usando atributos de la tabla base si es posible |

## Referencias
- Subagente: `gx-dataprovider-expert`
- RAG relacionado: `knowledge/rag/genexus-dataprovider-rag.md`
- Constitution: `knowledge/constitution.md`
