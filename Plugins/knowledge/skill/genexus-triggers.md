<!-- skill -->
# Reglas de disparo (rule-triggering events) en Transactions — Skill de Accion

> CORRECCION IMPORTANTE (verificada contra docs.genexus.com por el Researcher:
> sufijo `on <evento>;` en "Before Action Triggering events",
> https://docs.genexus.com/en/wiki?8283,Before+Action+Triggering+events ; lista de eventos
> del sistema en "Events in Transactions", https://docs.genexus.com/en/wiki?8042,Events+in+Transactions
> y "After Trn Event", https://docs.genexus.com/en/wiki?8045,After+Trn+Event):
> En GeneXus NO existe `Event AfterInsert` / `Event BeforeInsert` ni un bloque `Trigger <Nombre>`.
> `BeforeInsert`, `AfterInsert`, `BeforeUpdate`, `AfterUpdate`, `BeforeDelete`, `AfterDelete`
> son eventos de disparo que se agregan como sufijo `on <evento>;` al final de una **Rule**.
> Se escriben en la seccion Rules (partName "RulesPart"), NUNCA con `add_event` ni envueltos en
> `Event ... EndEvent`.

## Activar cuando el usuario pide
- "ejecuta codigo antes/despues de guardar en la Transaction"
- "auditoria automatica al insertar/actualizar"
- "agrega fecha de creacion/modificacion automaticamente"
- "valida integridad referencial antes de eliminar"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-triggers-rag.md` y
`knowledge/rag/genexus-transaction-rag.md` (seccion "Reglas de disparo ... en Transactions").

## Secuencia de herramientas

### Caso: agregar una regla con disparador a una Transaction existente
1. `check_object_exists` (objectName, objectType: "Transaction") -> verificar existencia
2. `get_rules_part` (objectName, objectType: "Transaction") -> leer reglas actuales
3. `set_part_content` (partName: "RulesPart") con la(s) regla(s) nueva(s), cada una con su sufijo
   `on <evento>;`, SIN borrar las reglas existentes. Ejemplos:
   - `msg("Registro creado") on AfterInsert;`
    - `PAuditar.call(ClienteId) on AfterUpdate;`
   - `error("No se puede eliminar") if Estado = 'Bloqueado' on BeforeDelete;`

### Caso: agregar variables auxiliares que la regla necesita
1. `get_variables_part` -> verificar variables requeridas
2. `add_variable` o `add_sdt_variable` por cada variable faltante
3. Luego agregar la regla con `set_part_content` (partName: "RulesPart") o `add_rule` (rule)

## Restricciones criticas
- Las reglas con disparador van en la seccion Rules (partName "RulesPart"), no en Events.
- No usar `add_event` ni `Event AfterInsert ... EndEvent` — no existe en GeneXus.
- No escribir `New` ni `For each` (acceso a datos) en la Transaction — delegar en un
  Procedure/BC con `Procedure.call()`.
- `error(...)`/condicion en un disparador `Before*` cancela la operacion; en un `After*` no
  la detiene (ya se persistio).
- Eventos del sistema validos en la seccion Events de una Transaction: Start, After Trn, Exit,
  TrackContext, OnMessage (e Insert/Update/Delete solo en Dynamic Transactions). Los eventos
  propios se declaran con el nombre entre comillas: `Event 'MiEvento'`.
