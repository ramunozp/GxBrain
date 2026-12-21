<!-- creado por RAMP -->
# Menu RAG — GeneXus

## Definición
El objeto `Menu` (antes `Dashboard`) es una pantalla nativa de navegación para **Android, Apple y Angular**; no aplica a web clásica. Sirve como punto de entrada o superficie de navegación.

## Estructura
- Control raíz `Menu` con `Control` = `List`, `Table` o `Tab` (tabs solo para pocos destinos de primer nivel).
- `Items`: acciones principales; `Notifications`: acciones secundarias o de alerta.
- Cada acción tiene propiedades como `Description`, `Image`, `Class` (y `UnselectedImage` en tabs).
- Cada acción se atiende con un evento del **mismo nombre**:
```
Event Customers
    ListCustomers()
EndEvent
```

## Reglas
- Nombre del evento = nombre de la acción declarada.
- Eventos cortos: solo navegación; la lógica va a Procedures, Data Providers o al Panel destino.
- Los objetos destino deben ser compatibles con el generador nativo.
- No duplicar lógica de navegación entre eventos.

## Herramienta
`add_menu_option` agrega una opción a un menú.

## Fuente
Nexa `object-menu.md`. La seguridad por opción ("permisos por rol") de versiones anteriores no tenía fuente.
