<!-- creado por RAMP -->
# UserControl RAG — GeneXus

## Definición
Control personalizado con archivo .control, scripts JS y propiedades expuestas.

## Estructura del objeto
Un UserControl es un objeto de la KB con dos secciones: la plantilla HTML (`#UserControlScreenTemplate`) y la definición de propiedades, eventos y scripts (`#UserControlProperties`, nodo `Definition`).

```
UserControl Selector
{
	#UserControlScreenTemplate
		<input type="number" value="{{ValorMin=0}}"/>
	#End

	#UserControlProperties
		<Definition auto="true" target="HTML" render-mode="first-time">
			<Property Name="ValorMin" Type="numeric" Default="0" Scope="RunTime" />
			<Script Name="Inicializar" When="AfterShow" Type="js">
				// código JavaScript del control
			</Script>
		</Definition>
	#End
}
```
- `Property`: `Name`, `Type` (`string`, `numeric`, `boolean`, `sdt`, `domain`), `Default`, `Scope` (`DesignTime` o `RunTime`).
- `Script`: `Name`, `When` (`AfterShow` o `BeforeShow`), `Parameters` (lista de nombres, sin tipos), `Type="js"`. Si tiene `Parameters`, se expone como método público del control.
- `auto="true"` infiere los nodos desde la plantilla; con `auto="false"` hay que declarar cada `Property` y `Event`.

## Reglas
- Propiedades con nombre semántico y tipo (`Caption`, `Value`, `Items`), no nombres visuales.
- Los eventos y métodos públicos se declaran explícitamente para la integración con el host.
- Usa `<slot></slot>` en la plantilla para aceptar contenido hijo desde el host.

Fuente: documentación oficial de GeneXus (objeto User Control).
