# Business Component Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-bc-expert`
> Basado en el runtime real de DotNetClasses (GxClasses)
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El BC debe tener propiedad `BusinessComponent = True` en la TRN base | ERROR | Sin esta propiedad no es un Business Component |
| R2 | Las reglas del BC deben ser coherentes con las reglas de la TRN base | ERROR | No pueden existir reglas contradictorias entre BC y TRN |
| R3 | Los atributos del BC deben corresponder exactamente con los de la TRN base | ERROR | Todo atributo del BC debe existir en la TRN base |
| R4 | Los eventos Load/Save/Delete deben manejarse con BC API | WARNING | Usar `Load()`, `Save()`, `Delete()` del BC, no SQL directo |
| R5 | El manejo de errores debe usar `Success()` y `GetMessages()` | INFO | Patron estandar: `if &bc.Success()` para validar operaciones |
| R6 | BC debe usar `&bc.Loaded` para verificar si Load() encontro el registro (runtime DotNetClasses) | WARNING | `&bc.Load()` no lanza excepcion si no existe; verificar `&bc.Loaded` |
| R7 | BC debe ejecutar `Commit` solo si `Success()` es true, `Rollback` en caso contrario | WARNING | Patron de transaccion: Save() + if Success() then Commit else Rollback |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si la TRN base no tiene `BusinessComponent = True`, sugerir activarlo | TRN sin BC flag | Agregar propiedad en reglas: `BusinessComponent = True` |
| C2 | Si se usa SQL directo en lugar de BC API, reemplazar por Load/Save/Delete | `Insert into ...` en BC | Convertir a `&bc.Load()`, `&bc.Save()` con manejo de errores |
| C3 | Sincronizar atributos faltantes del BC con la TRN base | Atributo en TRN no existe en BC | Agregar atributo faltante al BC con el mismo tipo |

## Referencias
- Subagente: `gx-bc-expert`
- RAG relacionado: `knowledge/rag/genexus-bc-rag.md`
- Runtime: DotNetClasses (GxClasses), from-anywhere-to-GeneXus
- Constitution: `knowledge/constitution.md`
