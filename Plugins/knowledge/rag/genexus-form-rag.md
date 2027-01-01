<!-- creado por RAMP -->
# Form RAG — GeneXus (Controles UI)

## Definición
Los controles de interfaz (campos, botones, grids, etiquetas) se definen en el **layout** del objeto, escrito en **GXML** (XML declarativo), no con una sintaxis de texto tipo `Web Form / Edit &nombre`. Aplica a Panel, WebPanel, WebComponent, MasterPage y Stencil.

## Estructura GXML de Panel (documentación oficial de GeneXus)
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

## GXML de WebPanel (`GxMultiForm`)
Un WebPanel no usa `smart`/`input`: su layout es un `GxMultiForm`. Los elementos del catálogo del plugin son `table`, `row`, `cell`, `data` (campo: `attribute="&amp;Var"`, `labelPosition="None"`), `action` (botón: `caption`, `onClickEvent="'Evento'"`, `class`), `simplegrid` (columnas `<item attribute="..."/>`), `grid` (con `collection="&amp;ColVar"`), `textblock`, `group`, `image`, `hyperlink` y `component` (WebComponent: `webObject="<guid>-<Nombre>"`).
```
<GxMultiForm rootId="1" version="html:15.0.0;layout:17.11.0"><Form id="1" type="layout"><detail><layout>
<table controlName="T1" tableType="Responsive"><row><cell><data attribute="&amp;Nombre" labelPosition="None"/></cell></row><row><cell><action controlName="BtnGuardar" caption="Guardar" onClickEvent="'Guardar'" class="Button"/></cell></row></table>
</layout></detail></Form></GxMultiForm>
```
Se escribe con `set_webform_content`, no con `set_part_content`.

## Reglas
- Todo control de entrada necesita variable o atributo vinculado; todo botón/acción necesita un evento.
- Un grid sin columnas/ítems definidos no muestra datos.
- El layout de un WebPanel se escribe con `set_webform_content` (GXML), no con `set_part_content`.

## No verificado
Los nombres de los elementos GXML de combo, checkbox y tab: confirma con `describe_control` / `list_controls` antes de escribirlos.
