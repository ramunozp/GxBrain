<!-- creado por RAMP -->
# Agent RAG — GeneXus

## Definición
El objeto `Agent` (agente de IA) existe en versiones recientes de GeneXus. **No se verificó que esté disponible en GeneXus 18 (build 18.0.14.56748)**; el skill `genexus-agent.md` asume que no lo está y no debe intentarse crearlo en esta KB.

## Invocación (según la documentación oficial de GeneXus)
Modo sincrónico (preferida la forma corta):
```
&Resultado = MiAgente(&Arg1, &ChatHistory, &CallResult)
&Resultado = MiAgente.Call(&Arg1, &ChatHistory, &CallResult)
```
Modo conversacional (solo si se necesita historial):
```
&ChatResult = MiAgente.Chat(&Arg1, &ChatHistory, &CallResult)
```
- Argumentos posicionales, en el orden y dirección de la regla `Parm` del agente.
- `&ChatHistory`: colección de `ChatMessage, GeneXus.ArtificialIntelligence`; `&CallResult`: `CallResult, GeneXus.Common`; `&ChatResult`: `ChatResult, GeneXus.ArtificialIntelligence`.

## Manejo de errores
```
If &CallResult.Fail()
    For &Message in &CallResult.GetMessages()
        msg(Format(!"%2 (%1): %3", &Message.Id, &Message.Type, &Message.Description), status)
    EndFor
    Return
EndIf
```

## No verificado
Estructura interna del objeto (prompt, herramientas): no se documenta aquí por falta de fuente.
