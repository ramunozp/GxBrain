# Formula Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-formula-expert`
> Basado en el runtime real de DotNetClasses y from-anywhere-to-GeneXus
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Sum() requiere un campo numerico como parametro | ERROR | No se puede sumar sobre VARCHAR o Date |
| R2 | Count() no admite campos no numericos sin filtro | WARNING | Count(*) o Count(CampoNumerico) |
| R3 | Group sin funcion de agregacion no tiene sentido | ERROR | GROUP BY sin Sum/Count/Avg/Max/Min |
| R4 | Las formulas de agregacion no pueden anidarse mas de 1 nivel | ERROR | `Sum(Max(...))` no permitido |
| R5 | Where en formulas debe usar atributos indexados | WARNING | Filtros sobre columnas no indexadas degradan performance |
| R6 | Avg() sobre campos enteros puede perder precision | WARNING | Considerar convertir a Numeric con decimales |
| R7 | `add()` usa GxBigNumber como tipo base para precision decimal (web-standard-functions) | INFO | La implementacion real en TypeScript usa GxBigNumber para evitar perdida de precision |
| R8 | `random()` retorna `number` entre 0 y 1 sin parametros | INFO | Funcion sin parametros segun web-standard-functions |
| R9 | `today()` retorna Date sin hora, `now()` retorna DateTime | WARNING | Distincion entre fecha sola y fecha+hora segun web-standard-functions |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si Group no tiene agregacion, agregar Count() por defecto | Group sin funcion | Agregar `= Count(Campo)` en el Group |
| C2 | Si la formula tiene 2+ niveles de anidacion, descomponer en variables | Anidacion excesiva | Separar en variables intermedias |
| C3 | Si se usa `add()` con tipos mixtos (number + string), normalizar a GxBigNumber | add() con tipos mixtos | Convertir ambos operandos a GxBigNumber antes de sumar |

## Referencias
- Subagente: `gx-formula-expert`
- Implementacion real: `genexuslabs/web-standard-functions` (TypeScript)
- RAG relacionado: `knowledge/rag/genexus-dataprovider-rag.md`
- Constitution: `knowledge/constitution.md`
