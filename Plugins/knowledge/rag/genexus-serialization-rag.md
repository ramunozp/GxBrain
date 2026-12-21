<!-- creado por RAMP -->
# Serialization RAG — GeneXus

## Definición
Todo elemento basado en SDT, Transaction como Business Component o colección soporta serialización a **JSON** y **XML** mediante métodos de la variable.

## Serializar
```
&json = &MySdt.ToJson()
&json = &MyCollection.ToJson()
&xml  = &MySdt.ToXml()
```
Admiten un indicador opcional (`ToJson(0)`): incluye (`True`, por defecto) o excluye (`False`) datos adicionales (`initialized`, `gx_mode`, `<campo>_z`, `<campo>_GXI`). Solo disponible en instancias BC de Transactions.

## Deserializar
Se carga **sobre la variable existente** y devuelve `Boolean` (éxito):
```
&IsOk = &MySdt.FromJson(&json)
&IsOk = &MySdt.FromJson(&json, &Messages)   // &Messages: SDT Messages para detalle de errores
&IsOk = &MySdt.FromXml(&xml)
```
Funciona igual con colecciones (`&MyCollection.FromJson(&json)`).

## Reglas
- Declarar la variable con el SDT/colección antes de llamar a `FromJson`/`FromXml`.
- Comprobar el resultado booleano antes de usar los datos.
- No existen `Tipo.FromJson(...)` estático ni `FromJsonList`: son sintaxis de versiones anteriores sin fuente.

## Fuente
Nexa `common-serialization.md`.
