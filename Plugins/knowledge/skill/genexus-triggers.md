<!-- skill -->
# Reglas de disparo (rule-triggering events) en Transactions — Skill de Accion

> Corrección (verificada contra docs.genexus.com):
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
`knowledge/rag/genexus-rules-rag.md` (seccion "Cuándo se dispara cada regla (Transaction)": dependencias, Default, asignaciones, `on <evento>`, cliente y servidor, con URL por afirmación).

## Secuencia de herramientas

### Caso: agregar una regla con disparador a una Transaction existente
1. `check_object_exists` (objectName, objectType: "Transaction") -> verificar existencia
2. `get_rules_part` (objectName, objectType: "Transaction") -> leer reglas actuales
3. `set_part_content` (partName: "RulesPart") con la(s) regla(s) nueva(s), cada una con su sufijo
   `on <evento>;`, SIN borrar las reglas existentes. Ejemplos:
   - `msg("Registro creado") on AfterInsert;`
    - `Msg('Cliente actualizado') on AfterUpdate;`
   - `error("No se puede eliminar") if Estado = 'Bloqueado' on BeforeDelete;`

### Caso: agregar variables auxiliares que la regla necesita
1. `get_variables_part` -> verificar variables requeridas
2. `add_variable` o `add_sdt_variable` por cada variable faltante
3. Luego agregar la regla con `set_part_content` (partName: "RulesPart") o `add_rule` (rule)

## Restricciones criticas
- Las reglas con disparador van en la seccion Rules (partName "RulesPart"), no en Events.
- No usar `add_event` ni `Event AfterInsert ... EndEvent` — no existe en GeneXus.
- No escribir `New` ni `For each` (acceso a datos) en la Transaction — delegar en un
  Procedure/BC (llamada por nombre, `NombreProcedure(args)`).
- Valores validos despues de `on` en una regla: BeforeValidate, BeforeInsert, BeforeUpdate, BeforeDelete, BeforeComplete, AfterValidate, AfterInsert, AfterUpdate, AfterDelete, AfterComplete, AfterLevel `<nivel>`.
- Llamar un Procedure desde una regla está permitido: `Proc(TrnId) on AfterInsert;` o, si devuelve un valor, `&ok = Proc(TrnId) if <condición> on AfterInsert, AfterUpdate;` (declara `&ok` en la Transaction). El Procedure no debe hacer `Commit`: el guardado lo confirma la Transaction.
- `error(...)`/condicion en un disparador `After*` no detiene la operacion (ya se persistio).
  Que `error(...)` en un `Before*` cancele la operacion: no verificado en la documentacion leida.
- Eventos del sistema validos en la seccion Events de una Transaction: Start, After Trn, Exit,
  TrackContext, OnMessage (e Insert/Update/Delete solo en Dynamic Transactions). Los eventos
  propios se declaran con el nombre entre comillas: `Event 'MiEvento'`.

## Resumen de cuándo se dispara (detalle en genexus-rules-rag.md)
- Las reglas se disparan por dependencia de datos, no por el orden en que están escritas. Un dato que cambia vuelve a disparar las reglas que dependen de él.
- `Default(att, expr)`: solo en Insert; no sobrescribe registros guardados. No es un evento de disparo.
- Una asignación sin condición corre en insert y en update; con `if insert` corre solo al insertar.
- `Error(...)` bloquea el guardado; `Msg(...)` solo avisa. Se valida en pantalla y otra vez en el servidor.
- Cláusula `dependencies`: sintaxis en docs.genexus.com 6868, sin ejemplo oficial. Valor anterior (`GetOldValue`): docs 6872 (contenido de comunidad). Ver `knowledge/rag/genexus-rules-rag.md`, secciones «Cláusula dependencies» y «Valor anterior».
- Valor propuesto desde otra tabla que el usuario puede ajustar: `Default(TrnPrecio, ProductoPrecio);` primero; si no se llena al elegir el producto, `dependencies` según 6868. Ver «Valor propuesto desde otra tabla» en `genexus-rules-rag.md`; el comportamiento al cambiar la FK se prueba en la KB.
