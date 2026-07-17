# Menu Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-menu-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Cada opcion de menu debe tener un link a objeto valido de la KB | ERROR | No pueden existir opciones sin destino o con destino roto |
| R2 | Los permisos de seguridad deben estar definidos por rol | WARNING | Cada opcion debe tener `SecurityLevel` o `SecurityPermission` |
| R3 | Las rutas de navegacion no deben duplicarse entre opciones | WARNING | Evitar ambiguedad en la navegacion del usuario |
| R4 | Los nombres de las opciones deben ser descriptivos y en idioma de la KB | WARNING | Nombres claros como "Gestion de Clientes", no "Opcion1" |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si una opcion no tiene link, marcarla como placeholder visual | Opcion sin destino | Convertir en separador o titulo de seccion no clickeable |
| C2 | Si hay rutas duplicadas, renombrar o fusionar opciones | Misma ruta en 2 opciones | Fusionar en una sola opcion con el nombre mas descriptivo |

## Referencias
- Subagente: `gx-menu-expert`
- RAG relacionado: Proximamente
- Constitution: `knowledge/constitution.md`
