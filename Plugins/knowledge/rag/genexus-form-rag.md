<!-- creado por RAMP -->
# Form RAG — GeneXus (Controles UI)

## Definición
Los controles de interfaz (campos, botones, grids, etiquetas) se definen en el **layout** del objeto, escrito en **GXML** (XML declarativo), no con una sintaxis de texto tipo `Web Form / Edit &nombre`. Aplica a Panel, WebPanel, WebComponent, MasterPage y Stencil.

## Estructura GXML (verificada en Nexa `object-panel.md` y `frontend-layout.md`)
```
<layout>
	<view>
		<smart name="MainTable" columns="100%" rows="auto;100%">
			<row>
				<cell>
					<label name="Title" caption="Clientes" class="text-title"/>
				</cell>
			</row>
			<row>
				<cell>
					<input name="ctlNombre" data="&amp;Cliente.Nombre" readonly="True"/>
				</cell>
			</row>
			<row>
				<cell>
					<action name="ButtonNuevo" caption="Nuevo" onClickEvent="'NuevoCliente'" class="button-primary"/>
				</cell>
			</row>
		</smart>
	</view>
</layout>
```
- Contenedores: `smart` (tabla con `columns`/`rows`), `row`, `cell`; grids: `smartGrid` (los eventos de carga son `Load`/`<grid>.Load`).
- `input` enlaza datos con `data="&amp;Variable"` (el `&` se escapa como `&amp;`); `action` dispara un evento con `onClickEvent="'NombreEvento'"` y requiere `Event 'NombreEvento'` en Events.
- Las clases (`class="..."`) deben existir en el Design System asociado.
- Identación con tabuladores, un atributo por línea si hay más de dos atributos.

## Reglas
- Todo control de entrada necesita variable o atributo vinculado; todo botón/acción necesita un evento.
- Un grid sin columnas/ítems definidos no muestra datos.
- Escribir el layout de un WebPanel con `set_webform_content` (GXML), no con `set_part_content`.

## No verificado
Los nombres exactos de atributos GXML específicos de WebPanel (distintos de los de Panel mostrados arriba) y de otros controles (combo, checkbox, tab): consultar el catálogo de elementos de GXML (`describe_control` / `list_controls`) antes de escribirlos.
