# Política de escritura de agentes autónomos (issue #5)

**Decisión del usuario: "activar = autorizar".** Un agente en ON puede escribir **sin aprobación** del usuario, pero solo:

1. con las tools de **una lista única** de escritura permitida, y
2. sobre **el objeto que lo disparó**.

Las llamadas del **chat del usuario no se filtran** por esta política. Al pasar un agente a **OFF** deja de poder escribir en el acto.

Fuente de verdad única: `nexus\GxBrain.Nexus.Plugin\Agents\AgentWritePolicy.cs` (+ `AgentWriteContext.cs`, contexto de la corrida).
Tests: `nexus\GxBrain.Nexus.Tools.Test\Mcp\AgentWritePolicyTests.cs`.

## Lista única de tools de escritura permitidas

`suggest_code_hunks`, `set_part_content`, `add_rule`, `add_event`, `add_variable`, `add_sdt_variable`, `update_variable`, `remove_variable`,
`add_transaction_attribute`, `remove_transaction_attribute` (salvo `deleteGlobal=true`), `add_transaction_level`, `add_sdt_item`, `add_sdt_level`, `table_manage_index`.

**Criterio:** modifican contenido o estructura **dentro de un único objeto existente** identificado por `objectName`.

**Fuera de la lista (siempre rechazadas para agentes):**

| Tool(s) | Motivo |
|---|---|
| `create_object`, `create_datastore`, `import_xpz`, `create_*`/`apply_design` de diseño | el destino es otro objeto (nuevo) o no hay objeto destino: incumplen "solo el objeto que lo disparó". Regla de `create_object`: **siempre rechazado** para agentes |
| `delete_object`, `rename_object`, `move_object_to_folder`, `restore_object`, `empty_recycle_bin` | destructivas o cambian la identidad del objeto |
| `update_object_property`, `set_webform_content`, `set_usercontrol_source`, `add_theme_*`, `add_urlrewrite_rule`, `add_external_method`, `add_dataselector_condition`, `add_menu_option` | ningún agente las usa hoy; se agregan en una línea de `AllowedWriteSet` si hace falta |
| `remove_transaction_attribute` con `deleteGlobal=true` | borra el atributo en toda la KB |
| `apply_plan`, `propose_phases`, `confirm_phases`, `get_phase_status`, `abort_phases`, `generate_kb_report` | flujos del chat/terminal |

Tools sintéticas permitidas: `get_context`, `validate_plan`, `get_plan_status`. En `validate_plan` cada acción del plan pasa por la política; si alguna no cumple, se rechaza el plan completo.

## Cómo se atribuye una llamada a un agente

Cada corrida de agente crea **su propio servidor MCP dedicado** (puerto propio, `opencode.json` apuntado a él solo durante la corrida) con un `AgentWriteContext` (agente, tipo y nombre del objeto disparador, `commented`).
Toda llamada que llega a ese servidor es de ese agente: no hay heurística por hilo ni por estado global. El servidor compartido (chat/terminal) **no** tiene contexto de agente y ya no usa `_chatTurnActive`.
Si no se puede crear el servidor dedicado, **la corrida se cancela** (fail-closed). Las llamadas de descomposición en fases también van al servidor dedicado.

## Matriz

Leyenda: **P** = permitido · **R** = rechazado (Log.Warn, mensaje de motivo al agente) · **C** = convertido a comentario.
"Escritura permitida" = tool de la lista, sobre el objeto disparador. "Fuera del objeto" = tool de la lista, otro `objectName`/`objectType`. "No listada" = tool fuera de la lista o inexistente.

### Agente ON

| Camino | Acción | `commented: true` | `commented: false` |
|---|---|---|---|
| **Agente, servidor dedicado (MCP en vivo)** | Lectura | P | P |
| | Escritura de código completo (`set_part_content`/`add_rule`/`add_event`) | R (solo `suggest_code_hunks`) | P (activo) |
| | `suggest_code_hunks` | P (comentado, inerte) | R (debe escribir código activo) |
| | Otra escritura permitida (variables, atributos, SDT, índices) | P | P |
| | Escritura fuera del objeto disparador | R | R |
| | Tool no listada | R | R |
| **Flush en vivo** (`ExecuteWriteAction` → batch → `FlushPendingBatchForObject`) | Lo anterior (la política se repite en `ExecuteWriteAction` como defensa en profundidad; destino y `agentName` se fuerzan desde el contexto) | igual que la fila "MCP en vivo" | igual que la fila "MCP en vivo" |
| **Acciones finales** (`resp.Actions` y plan de `validate_plan`, ejecutadas por el coordinador) | Escritura de código completo | **C** (se convierte a comentario atribuido) | P (activo) |
| | `suggest_code_hunks` | P (inerte) | P (inerte) |
| | Otra escritura permitida | P | P |
| | Escritura fuera del objeto | R (se descarta el plan completo) | R (se descarta el plan completo) |
| | Tool no listada | R (se descarta el plan completo) | R (se descarta el plan completo) |
| **Chat del usuario** (servidor compartido) | cualquier acción | sin filtro de política (flujo normal de aprobación del chat) | idem |

La política se evalúa **dos veces** en acciones finales: sobre `resp.Actions` antes de validar y sobre el plan ya validado/corregido por Sentinel, justo antes de ejecutarlo.

### Agente OFF

| Situación | Resultado |
|---|---|
| Corrida en vuelo al ejecutar `/agent off` | el contexto se **revoca** (toda llamada posterior, lectura o escritura, es R); se cancela la llamada al LLM; no se reintenta; no se aplica el flush ni las acciones finales; se descartan sus propuestas pendientes del batch |
| Corridas diferidas / en cola de espera (plan activo, objeto bloqueado) | se **descartan** |
| Corrida que arranca estando OFF (diferida que ya se había despachado) | se cancela antes de llamar al LLM |
| Cambios ya aplicados antes del `/agent off` | **no se revierten** (quedan en la KB; se deshacen con el historial de GeneXus) |

## Cambios de comportamiento a tener en cuenta

- `create_object` ya **no** se permite a agentes (antes `AgentLiveSafeNonCodeTools` lo permitía en vivo y `AgentForbiddenTools` lo bloqueaba: se contradecían).
- Con `commented: false`, `set_part_content`/`add_rule`/`add_event` ahora **sí** se pueden llamar en vivo (antes `AgentForbiddenTools` las bloqueaba aunque el prompt las pedía).
- `_allowedTools` (tools declaradas del agente) ahora también se aplica en `tools/call` y a las tools sintéticas, no solo en `tools/list`.
- Un agente sin `tools:` declaradas (legado) ahora también usa servidor dedicado (con `get_context`, sin restricción por lista declarada pero con la política).
