<!-- creado por RAMP -->
# GxBrain — Recuperar Versión Histórica de Objeto

## Problema que resuelve
El usuario quiere ver el código fuente (source, rules, events) de una versión específica de un objeto GeneXus, no solo el historial de cambios.

## Solución
`get_object_version` toma el `versionId` obtenido previamente de `get_object_history` y retorna:
- Nombre y comentario de la versión
- Timestamp, usuario y operación del cambio
- Contenido serializado del objeto en ese momento

## Limitaciones conocidas
- Si la KB no tiene historial de contenido habilitado, `content` puede venir vacío
- `versionId` es numérico y debe obtenerse de `get_object_history` primero
- Solo funciona para objetos que tienen historial en el UDM

## Ejemplo de uso
1. Usuario pide "ver el código de la versión 3 de Saludar"
2. LLM detecta que necesita primero el historial para obtener el versionId
3. Ejecuta `get_object_history(objectName="Saludar", objectType="Procedure")`
4. El historial retorna entries con `versionId` (ej: 3, 2, 1)
5. LLM ejecuta `get_object_version(objectName="Saludar", objectType="Procedure", versionId=3)`
6. El contenido de la versión se presenta al usuario

## Fallback
Si `get_object_version` falla o retorna contenido vacío:
- Informar al usuario que el contenido histórico no está disponible
- Sugerir restaurar el objeto desde papelera de reciclaje si fue eliminado
- Sugerir exportar el XPZ actual como backup
