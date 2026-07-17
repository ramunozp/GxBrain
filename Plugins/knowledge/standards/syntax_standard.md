# Syntax Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-syntax-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Las palabras clave deben escribirse en PascalCase | ERROR | `For Each` no `for each`, `EndIf` no `endif` |
| R2 | Las variables deben usar prefijo `&` | ERROR | `&nombre` no `nombre` |
| R3 | Las llamadas a Procedures deben usar `Call 'Nombre'` | ERROR | `Call 'Validar'` no `Validar()` |
| R4 | Los comentarios de una linea usan `//`, no `#` ni `/* */` | ERROR | GeneXus solo soporta `//` para comentarios inline |
| R5 | Los bloques If/EndIf, For/EndFor deben estar correctamente cerrados | ERROR | EndIf faltante causa error de compilacion |
| R6 | Los strings pueden usar comillas simples `'texto'` o dobles `"texto"` indistintamente. Por convencion se usan simples. | INFO | `msg = 'Error'` y `msg = "Error"` son validos |
| R7 | No existen las funciones `Sqrt()` ni `Power()` en GeneXus | ERROR | Raiz cuadrada y potencia se hacen con el operador `**` (`&x ** 0.5` para raiz, `&base ** &exp` para potencia), no con funciones |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si una keyword esta en minusculas, capitalizarla | `for each` en vez de `For Each` | Corregir a PascalCase |
| C2 | Si una variable no tiene `&`, agregarlo | `resultado` sin `&` | Renombrar a `&resultado` |
| C3 | (eliminada — ambas comillas son validas en GeneXus) | — | — |
| C4 | Si el codigo usa `Sqrt(&x)` o `Power(&x, &y)`, reemplazar por el operador `**` | `Sqrt(&x)` / `Power(&x, &y)` | `&x ** 0.5` / `&x ** &y` |

## Referencias
- Subagente: `gx-syntax-expert`
- RAG relacionado: `knowledge/skill/genexus-sintaxis.md`
- Constitution: `knowledge/constitution.md`
