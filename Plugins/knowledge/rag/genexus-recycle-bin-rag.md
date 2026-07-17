<!-- creado por RAMP -->
# Papelera de Reciclaje — GxBrain

## ¿Qué es la papelera de reciclaje?
Cuando se elimina un objeto de la KB con `delete_object`, GxBrain guarda automáticamente una copia del objeto en la papelera (si la DB está configurada). Los objetos eliminados pueden restaurarse usando `restore_object`.

## Tools disponibles

### `list_recycle_bin` — Ver objetos eliminados
Lista todos los objetos en la papelera de la KB actual, ordenados por fecha de eliminación.

```json
{
  "tool": "list_recycle_bin",
  "parameters": {}
}
```
Retorna: `{ count, items: [{Id, ObjectName, ObjectType, deletedAt}] }`

---

### `restore_object` — Restaurar un objeto eliminado
Restaura el objeto más recientemente eliminado con ese nombre y tipo. Si el objeto ya existe en la KB, lo **sobreescribe**.

```json
{
  "tool": "restore_object",
  "parameters": {
    "objectName": "ClienteTrn",
    "objectType": "Transaction"
  }
}
```

⚠️ Si el objeto fue eliminado varias veces, restaura la **versión más reciente**.

---

### `empty_recycle_bin` — Vaciar la papelera
Elimina permanentemente todos los objetos de la papelera de la KB actual. **Esta operación es irreversible.**

```json
{
  "tool": "empty_recycle_bin",
  "parameters": {
    "confirm": true
  }
}
```
`confirm` debe ser `true` explícitamente — si es `false`, la operación no se ejecuta.

## Flujo recomendado para restaurar

1. Usar `list_recycle_bin` para ver qué hay en la papelera
2. Identificar el objeto a restaurar (nombre y tipo)
3. Usar `restore_object` con el nombre y tipo exactos
4. Verificar que el objeto fue restaurado con `check_object_exists`

## Flujo recomendado para limpiar

1. Usar `list_recycle_bin` para revisar los objetos que serán eliminados permanentemente
2. Si es necesario, usar `restore_object` para recuperar objetos importantes antes de vaciar
3. Usar `empty_recycle_bin` con `confirm: true` para vaciar completamente

## Notas importantes

- La papelera es **por KB**: cada Knowledge Base tiene su propia papelera
- Si la DB no está configurada, la papelera no está disponible y `delete_object` elimina sin guardar copia
- `empty_recycle_bin` elimina **todos** los objetos de la papelera de la KB actual, no solo los restaurados
- `restore_object` marca el registro como restaurado pero mantiene el historial en la DB (trazabilidad)
- Los objetos en la papelera ocupan espacio en la base de datos — considerar vaciar periódicamente
- La timestamp `deletedAt` indica cuándo fue eliminado el objeto
