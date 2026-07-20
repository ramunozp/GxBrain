# GeneXus General — Reglas estructurales mínimas

Variables: prefijo `&` obligatorio
Keywords: PascalCase (`For Each`, `EndFor`, `If`, `Else`, `EndIf`, `Do While`, `EndDo`, `Case`, `EndCase`, `Where`, `Order`, `Group By`)
`ElseIf` NO EXISTE en GeneXus (error real reproducido: `Invalid attribute 'ElseIf'`) — para "else if" anidar `Else` + `If` propio, cada uno con su propio `EndIf`.
Strings: comillas simples `'texto'` o dobles `"texto"`
parm(): multilinea con tab, direcciones in:/out:/inout: explícitas
Tipos primitivos: `Character`, `VarChar`, `LongVarChar`, `Numeric`, `Date`, `DateTime`, `Boolean`, `Image`, `GUID`, `BlobFile`
Módulos: `Root Module` por defecto

---

## Distinción importante: Parts (SDK) vs Secciones de código

- **Parts** (SourcePart, EventsPart, etc.): componentes internos del objeto en el IDE/SDK. Se acceden programáticamente via `obj.Parts.Get<SourcePart>()`.
- **Secciones de código** (`#Rules`, `#Variables`, `#Events`, `#Source`, `#Properties`): divisiones dentro del texto fuente del objeto. Son la representación textual de las Parts.

---

## Parts por tipo de objeto (SDK)

| Objeto | Parts |
|--------|-------|
| Procedure | SourcePart, RulesPart, VariablesPart |
| DataProvider | SourcePart, RulesPart, VariablesPart |
| Transaction | TablePart, IndexPart, RulesPart, EventsPart, VariablesPart |
| WebPanel | EventsPart, RulesPart, VariablesPart, WebFormPart |
| Panel (Mobile) | EventsPart, RulesPart, VariablesPart, FormPart |
| Report | SourcePart, RulesPart, VariablesPart |
| MasterPage | SourcePart, RulesPart, VariablesPart |
| BC | SourcePart, RulesPart, VariablesPart |
| DataSelector | RulesPart, VariablesPart |
| Table | TablePart, IndexPart |
| DataView | SourcePart |
| URLRewrite | RulesPart |
| SDT | SDTPart |
| Query | sin SourcePart (SQL declarativo) |
| Domain | sin SourcePart (solo propiedades) |
| Stencil | sin SourcePart |
| DSO | sin SourcePart |
| WebComponent | sin SourcePart |
| UserControl | sin SourcePart |
| File | sin SourcePart |
| Folder | sin SourcePart |
| Menu | sin SourcePart |
| Dashboard | sin Parts (widgets) |
| Image | sin Parts (recurso binario) |
| Document | sin Parts (plantilla) |
| Theme | sin Parts (CSS) |
| SubTypeGroup | sin Parts (herencia) |
| DeploymentUnit | sin Parts (configuración) |
| BPD | sin Parts (BPMN) |
| ExternalObject | sin Parts (wrapper) |
| Language | sin Parts (traducción) |
| Agent | sin Parts (disponible en GX19+, no en GX18) |
