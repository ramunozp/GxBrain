<!-- creado por RAMP -->
# Security RAG — GeneXus

## Definición
La seguridad integrada de GeneXus usa **GAM (GeneXus Access Manager)**. Se activa a nivel de versión de la KB con la propiedad **Enable Integrated Security**; al activarla se importan los objetos GAM a la KB.

## Nivel de seguridad por objeto
La propiedad **Integrated Security Level** define el nivel por defecto a nivel de versión y se puede sobrescribir en cada objeto:

| Nivel | Exige |
|---|---|
| `None` | Nada (público) |
| `Authentication` | Usuario autenticado (en objetos web se verifica también en cada llamada AJAX) |
| `Authorization` | Usuario autenticado y con permiso sobre el objeto |

- Los permisos se generan al hacer Build y se verifican en runtime solo cuando el nivel es `Authorization`.
- Fuente: material oficial de GeneXus Training sobre GAM ("Introduction to GAM", "Authorization with GAM"). Valor por defecto a nivel de versión: `Authentication` (según el mismo material).

## En un objeto API (anotaciones)
Solo en la definición de servicios de un objeto `API` existen las anotaciones `[SecurityLevel(None|Authentication|Authorization)]` (por defecto `None`) y `[SecurityPermission("<permiso>")]` antes de la declaración del servicio (Fuente: documentación oficial de GeneXus.). **No son sintaxis válida** sobre Procedures, WebPanels ni Transactions: ahí el nivel se configura como propiedad del objeto.

## Reglas
- Usar `None` solo en endpoints genuinamente públicos.
- Objetos que modifican datos: mínimo `Authentication`; los administrativos, `Authorization`.
- Servicios de un API sin `SecurityPermission` quedan abiertos a cualquier usuario del nivel indicado.
- Documentar el rol/permiso GAM requerido por objeto.

## Sin verificar
Nombres exactos de la propiedad de permiso a nivel de objeto y la API de GAM en código (`GAMRepository`, `HasPermission`…): ver `genexus-gam-webpanel-rag.md` y confirmar contra la KB antes de usarlos.
