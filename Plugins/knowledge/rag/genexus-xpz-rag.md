<!-- creado por RAMP -->
# XPZ Tools — GxBrain

## ¿Qué es un XPZ?
Un archivo XPZ es el formato de exportación/importación de GeneXus. Es un ZIP que contiene objetos de la KB en formato XML. Se usa para mover objetos entre KBs, hacer backups o distribuir componentes.

## Tools disponibles

### `read_xpz` — Leer contenido de un XPZ
Lista los objetos que contiene un XPZ **sin importarlos ni modificar la KB**.

```json
{
  "tool": "read_xpz",
  "parameters": {
    "filePath": "C:\\exports\\mis_objetos.xpz"
  }
}
```
Retorna: `{ totalCount, objects: [{Name, Type}] }`

---

### `export_objects_xpz` — Exportar objetos a XPZ
Exporta uno o varios objetos a un archivo XPZ. El usuario **siempre debe indicar la ruta** donde guardar el archivo.

```json
{
  "tool": "export_objects_xpz",
  "parameters": {
    "objectNames": "ClienteTrn,ProveedorTrn",
    "objectType": "Transaction",
    "filePath": "C:\\exports\\transacciones.xpz"
  }
}
```

Para exportar **todos** los objetos de un tipo:
```json
{
  "tool": "export_objects_xpz",
  "parameters": {
    "objectNames": "*",
    "objectType": "Procedure",
    "filePath": "C:\\exports\\todas_las_proc.xpz"
  }
}
```

Para exportar Transactions **sin código ni variables** (solo estructura):
```json
{
  "tool": "export_objects_xpz",
  "parameters": {
    "objectNames": "ClienteTrn",
    "objectType": "Transaction",
    "filePath": "C:\\exports\\estructura.xpz",
    "onlyStructure": true
  }
}
```
⚠️ `onlyStructure` **solo aplica a Transactions**: úsalo solo con ellas. En GeneXus 16 no está disponible y retorna error.

---

### `import_xpz` — Importar objetos desde XPZ
Importa los objetos de un XPZ a la KB activa.

```json
{
  "tool": "import_xpz",
  "parameters": {
    "filePath": "C:\\exports\\mis_objetos.xpz",
    "overwrite": false
  }
}
```
`overwrite: true` sobreescribe objetos existentes en la KB.

---

### `open_xpz_objects` — Abrir objetos del XPZ en el editor
Lee el XPZ, busca cada objeto en la KB actual y lo abre en el editor de GeneXus. **No importa el XPZ**. Útil para revisar qué contiene un XPZ antes de importarlo.

```json
{
  "tool": "open_xpz_objects",
  "parameters": {
    "filePath": "C:\\exports\\mis_objetos.xpz"
  }
}
```
Retorna: `{ opened: [{Name, Type}], notFound: [{Name, Type}] }`

## Flujo recomendado para exportar

1. Verificar que los objetos existen con `check_object_exists` o `search_kb_objects`
2. Exportar con `export_objects_xpz` indicando la ruta completa
3. Verificar el resultado con `read_xpz` si se quiere confirmar el contenido

## Flujo recomendado para importar

1. Leer el XPZ con `read_xpz` para verificar su contenido
2. Opcionalmente, usar `open_xpz_objects` para revisar los objetos antes de importar
3. Importar con `import_xpz` indicando `overwrite: true/false` según corresponda

## Reglas importantes

- `filePath` siempre debe ser una **ruta absoluta** que termine en `.xpz`
- El usuario siempre provee la ruta — no inventar ni asumir rutas
- `onlyStructure` solo funciona con `objectType: "Transaction"`
- Si el directorio de destino no existe, se crea automáticamente
- `objectNames` puede ser nombres separados por coma, un solo nombre, o `*` para todos los objetos del tipo
