<!-- rag -->
# Messages — Contexto GeneXus

## Definición
Sistema de mensajes estructurados de GeneXus. Permite acumular múltiples mensajes (errores, advertencias, info) en una colección tipada en lugar de usar `msg()` puntual. Es el mecanismo estándar para recuperar errores de BC y operaciones de persistencia.

## Variables requeridas

| Variable | Tipo GeneXus | Rol |
|----------|-------------|-----|
| `&Message` | `Messages.Message, GeneXus.Common` | Elemento individual |
| `&Messages` | `Messages, GeneXus.Common` | Colección de mensajes (ya es colección: no uses `Collection = 'True'`) |

## Propiedades de Messages.Message

| Campo | Tipo | Requerido | Default sugerido |
|-------|------|-----------|-----------------|
| `Id` | VarChar(128) | Sí | `!"MSG-001"` (prefijo `!` = non-translatable) |
| `Type` | `MessageTypes, GeneXus.Common` | Sí | `MessageTypes.Info` |
| `Description` | VarChar(256) | Sí | texto del mensaje |

## Valores de MessageTypes

| Valor | Uso |
|-------|-----|
| `MessageTypes.Error` | Error que impide continuar |
| `MessageTypes.Warning` | Advertencia no bloqueante |
| `MessageTypes.Info` | Mensaje informativo |
| `MessageTypes.Debug` | Solo en desarrollo |

## Sintaxis — agregar un mensaje

```geneexus
// &Messages y &Message se declaran antes con add_sdt_variable (Messages y Messages.Message)
&Message = new()
&Message.Id = !"ERROR_001"
&Message.Type = MessageTypes.Error
&Message.Description = "Descripción del error"
&Messages.Add(&Message)
```

Las colecciones usan índice base 1: `&Messages.Count` cuenta los mensajes y `&Messages.Item(1)` es el primero. Para recorrerlas: `For &Message in &Messages` … `EndFor`.

## Sintaxis — verificación de Success() con BC

```geneexus
&cliente.Save()
If &cliente.Success()
    Commit
Else
    For &msg In &cliente.GetMessages()
        msg(&msg.Description, status)
    EndFor
    Rollback
EndIf
```

## Limpiar la colección
`&Messages.Clear()` vacía los mensajes antes de un bloque nuevo. Es un método de colección (ver `genexus-variable-rag.md`).

## Parts disponibles
`Messages` y `Messages.Message` son tipos built-in — no tienen Parts propios. Se usan dentro de SourcePart o EventsPart de cualquier objeto con VariablesPart.

## Relaciones
- BC (Business Component): `obj.GetMessages()` retorna colección `Messages`
- Procedure: acumula mensajes en `&Messages` para retornar al llamador
- WebPanel/Transaction: muestra mensajes en EventsPart (Accept, Start, etc.)

## Errores comunes

| Error | Causa | Corrección |
|-------|-------|-----------|
| `msg()` en lugar de `Messages.Add()` | `msg()` es temporal, no acumula | Usar patrón new() + Add() |
| `&Messages = new()` antes del elemento | Inicializar colección borra mensajes previos | Solo usar si se quiere limpiar explícitamente |
| `&Messages.Add(&var)` donde `&var` no es `Messages.Message` | El argumento debe ser un objeto `Messages.Message`, no cualquier variable | Usar siempre el patrón completo: `&Message = new()` → asignar Id/Type/Description → `&Messages.Add(&Message)` |
| Save() sin Success() | Errores del SDK no se capturan | Siempre verificar Success() antes de Commit |
