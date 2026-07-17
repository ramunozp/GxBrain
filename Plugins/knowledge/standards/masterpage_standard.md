# MasterPage Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-masterpage-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Debe contener al menos un `ContentPlaceHolder` para las paginas hijas | ERROR | Sin ContentPlaceHolder las paginas no pueden heredar contenido |
| R2 | Los menus globales deben inicializarse en el evento Start | WARNING | La navegacion global debe cargarse al inicio de la sesion |
| R3 | Los estilos CSS globales deben definirse en el encabezado | INFO | Consistencia visual en todas las paginas hijas |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta ContentPlaceHolder, agregar uno principal en el cuerpo | MasterPage sin placeholder | Insertar `ContentPlaceHolder MainContent` en el Web Form |

## Referencias
- Subagente: `gx-masterpage-expert`
- RAG relacionado: Proximamente
- Constitution: `knowledge/constitution.md`
