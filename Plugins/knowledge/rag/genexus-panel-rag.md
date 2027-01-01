<!-- creado por RAMP -->
# Panel RAG — GeneXus (Android / Apple / Angular)

## Definición
Un `Panel` (o `SDPanel`) define una pantalla multiplataforma para Android, Apple y Angular. Familia relacionada: `WebPanel` (páginas web), `MasterPanel` (layout compartido), `MasterPage` (layout web compartido), `WebComponent` y `Stencil` (secciones reutilizables). Partes: Events, Rules, Variables y Layout (GXML).

## Reglas clave
- `ClientStart` (solo nativo) y `<navegación>.Start` preparan la UI en el cliente; `Start` corre en el servidor una vez; `Refresh`/`Load` cargan datos; `Back` (solo nativo) controla el retroceso (cuerpo vacío lo deshabilita; `Return` cierra la pantalla).
- Parámetros de entrada/salida con la regla `parm(in: &x, out: &y);` en Rules.
- El layout se edita con GXML en la parte Layout; las clases usadas deben existir en el Design System asociado.
- Eventos de control nativos: `Tap`, `DoubleTap`, `LongTap`, `Swipe*`, `Drag`, `Drop`.

Fuente: documentación oficial de GeneXus (Panel y eventos).


# Eventos en GeneXus

## Definicion

Los eventos son bloques de codigo declarativo que permanecen inactivos hasta que son disparados por acciones del usuario o del sistema.

## Sintaxis general
~~~text
Event <event-name>
	<event-code>
EndEvent
~~~

## Qualifiers (contexto)
- `[WEB]`: Solo en interfaz Web
- `[WIN]`: Solo en Windows GUI
- `[TEXT]`: Solo en interfaz texto
- `[BC]`: Solo como Business Component

Ejemplo con qualifier BC:
~~~
[BC]
{
	Event Start
		msg(!"[INFO] BC started", status)
	EndEvent
}
~~~

## Eventos por tipo de objeto

### WebPanel
~~~text
Events
	Start      // Se ejecuta al cargar (primero)
	Load       // Despues de Start, datos listos
	Refresh    // Refresca pantalla sin perder estado
	Enter      // Procesa formulario (web)
	'<custom>' // Eventos de botones
~~~
Orden de ejecucion:
1. `Start`
2. `Refresh` → `<grid>.Refresh`
3. `Load` → `<grid>.Load` (una ejecucion por fila cargada)
4. Eventos de usuario: `Enter`, botones, control events

Control events (Web):
- `Click`: Click izquierdo
- `DblClick`: Doble click
- `IsValid`: Post-validacion
- `ControlValueChanged`: Despues de cambiar valor
- `ControlValueChanging(&arg)`: Durante cambio de valor

### Transaction
~~~text
Events
	Start           // Al abrir la pantalla
	After Trn       // Despues de la transaccion
	Exit            // Al salir
~~~

### Panel (Mobile/Native)
~~~text
Events
	ClientStart     // Inicializacion de variables de sesion
	Refresh         // Recarga de datos
	Back            // Navegacion hacia atras
~~~

Control events (Native):
- `Tap`: Toque corto
- `DoubleTap`: Dos toques rapidos
- `LongTap`: Toque y mantener
- `Swipe`: Deslizar
- `SwipeTop/SwipeLeft/SwipeRight/SwipeBottom`: Deslizar direccional
- `Drag`: Inicia operacion de arrastre
- `Drop(&arg)`: Recibe dato arrastrado

### Procedure
Los Procedures NO tienen eventos. Usan un bloque secuencial de codigo de arriba a abajo.

## Constraints
- Solo usar nombres de evento predefinidos segun tipo de objeto
- Qualifiers deben usar forma de bloque para eventos agrupados
- El codigo de evento NO debe usar punto y coma al final de statements
- Para eventos de `API`, NUNCA usar comandos de acceso directo a BD (`For each`, `New`, `Delete`, `Commit`, `Rollback`)

## Partes validas para set_part_content

| Valor `partName` | Que actualiza | Objetos aplicables |
|-----------------|---------------|-------------------|
| `"SourcePart"` | Codigo fuente | Procedure, DataProvider, Report (MasterPage y DataView: no verificado) |
| `"EventsPart"` | Eventos | WebPanel, Transaction, BC, Panel, WorkPanel, WorkWith, MasterPage |
| `"RulesPart"` | Reglas | Procedure, Transaction, WebPanel, Panel, WorkWith (DataSelector: usar `add_dataselector_condition`; URLRewrite: usar `add_urlrewrite_rule`) |
| `"ServiceGroupSourcePart"` / `"DocumentationPart"` | Servicios / documentacion | Segun tipo |

No existe `conditions`. WebPanel y Transaction NO tienen `SourcePart`.

### Reglas de contenido por part
- `partName="SourcePart"` → SOLO el codigo nuevo, SIN wrappear en Event/EndEvent (Procedure/DataProvider). Ej: `msg('hola')`
- `partName="EventsPart"` → el codigo DEBE ir wrappeado en Event..EndEvent. Ej: `Event Start\n  msg('hola')\nEndEvent`
- `partName="RulesPart"` → SOLO la regla, sin wrappers. Ej: `parm(in:&x);`

## Referencias
- Fuente: documentación oficial de GeneXus (eventos comunes).
- Panel: `genexus-webpanel.md`
