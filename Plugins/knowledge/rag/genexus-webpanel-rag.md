<!-- creado por RAMP -->
---
depends_on: [genexus-events-rag.md]
---
# WebPanel RAG — GeneXus

## Definición
Objeto de interfaz web sin persistencia automática (listados, búsquedas, dashboards, formularios propios). Sus partes son: **Events**, **Rules**, **Variables** y **Web Form** (layout). No tiene `SourcePart`: el código va en eventos. Un WebPanel también puede usarse como Web Component (ver `genexus-webcomponent-rag.md`).

## Eventos (verificados en la documentación de Nexa `object-panel` / `common-events`)
Formato: `Event <nombre>` … `EndEvent`, sin `;` al final de las sentencias.

| Evento | Cuándo corre |
|---|---|
| `Start` | Una vez, al iniciar (datos y UI web) |
| `Refresh` / `<grid>.Refresh` | Carga fija de datos |
| `Load` / `<grid>.Load` | Carga del grid: una vez por fila si el grid tiene tabla base; una sola vez si no la tiene |
| `Enter` | Confirmación (solo web) |
| `'<nombre>'` | Acción personalizada; obligatorio para botones |
| `<control>.<evento>` | Evento de control (p. ej. `Click`) |

Orden: `Start` → `Refresh` → `Load` → eventos de usuario.

## Ejemplo
```
Event Start
    &contador = 0
    Do 'Inicializar'
EndEvent

Event 'ListarClientes'
    For Each Cliente
        Order ClienteNombre
        Where ClienteActivo = true
        &nombre = ClienteNombre
    EndFor
EndEvent

Sub 'Inicializar'
    &activo = true
EndSub
```
- `For Each` dentro de eventos: sintaxis completa en `genexus-procedure-rag.md`. `Order <atributo>` es una cláusula de ordenamiento, NO una tabla base. El nombre tras `For Each` es el de la Transaction (o `Transaction.Nivel`), nunca el nombre físico de tabla.
- Las subrutinas se definen con `Sub '<nombre>'` … `EndSub` y se invocan con `Do '<nombre>'`.

## Reglas clave
- Toda variable usada en eventos o controles debe estar declarada en la parte Variables.
- Todo botón necesita un evento `'<nombre>'` asociado; un control de entrada necesita variable o atributo vinculado.
- El layout (Web Form) se escribe con `set_webform_content` (GXML), nunca con `set_part_content` sobre `WebFormPart`/`SourcePart`.
- `New(<Transaction>)`, `Delete(<Transaction>)` o `Commit` directos en un evento de WebPanel pueden ser rechazados por GeneXus (`src0206: 'New' command is out of scope`). Solución: moverlos a un Procedure o Business Component y llamarlo desde el evento.

## Ver también
Seguridad: `genexus-security-rag.md`, `genexus-gam-webpanel-rag.md`. Controles de formulario: `genexus-form-rag.md`. Chameleon: `skill\genexus-chameleon-components.md`. Principios de diseño: `skill\genexus-design-principles.md`.
