# Changelog

Cambios por build de GxBrain (versión `0.1.0.x`), de la más nueva a la más vieja.

## 0.1.0.1853

- El login con GitHub ahora falla cerrado: sin servicio de login o sin sesión no se ejecuta nada (`LoginGuard`, único punto de verdad).
- MCP: sin sesión `tools/list` solo publica las 4 tools de login. Después de iniciar sesión puede ser necesario reconectar el cliente.
- Panel: sin sesión solo se atienden los mensajes del login. Agentes, fases, documentación, validación y aplicación de planes y `opencode serve` quedan bloqueados.
- Al cerrar la sesión (o si GitHub la rechaza) se cancelan las llamadas al modelo, los agentes, las fases y se detienen los `opencode serve`; al iniciarla se reanuda sin reiniciar GeneXus.
- Quedan libres del login: chequeo de modelos gratis, avisos de GitHub y lectura periódica de la KB para el contexto.

## 0.1.0.1849

- Skill `genexus-gxtools` y RAG de gxtools: documentan las 5 tools de patrones/WorkWithPlus (parámetros, flujo para leer un objeto con patrón aplicado, regla de oro antes de editar un objeto generado) y las 4 de login. Conteo actualizado: 89 tools reales + 9 sintéticas.
- Ya no dicen "WorkWithPlus no está soportado": los patrones se leen, no se aplican.

## 0.1.0.1848

- La lista "Usado por" queda activa: GxBrain avisa al servicio `https://gxbrain-usado-por.gxbrain.workers.dev/registrar`.
- Deploy único en `Plugins\DEPLOY` (antes la DLL y el package también se copiaban a `V3.1\DEPLOY`, que quedaba incompleto).

## 0.1.0.1847

- Lista pública "Usado por": al validarse la sesión con GitHub se registra el usuario (avatar y nombre) en el README, mediante un Cloudflare Worker (`services/usado-por`). El cliente queda desactivado hasta completar `UsadoPorConfig.ServiceUrl` con la URL del Worker.
- La tarjeta de login, las respuestas de `gxbrain_login` y el README avisan que el usuario aparece en la lista.
- `ILoginObserver.OnLoggedIn` se llama también al validar la sesión guardada.

## 0.1.0.1845

- Login obligatorio con GitHub (device flow, una sola vez por usuario de Windows, independiente de la KB). Se guarda en el Administrador de credenciales de Windows (`GxBrain:GitHub`) y funciona sin internet si ya hay sesión guardada; un 401 de GitHub borra la credencial.
- Chat: tarjeta "Inicia sesión con GitHub" (código, copiar, abrir GitHub), avatar y nombre en la barra y "Cerrar sesión". Sin sesión el chat no procesa prompts.
- MCP: sin sesión, `tools/call` (salvo las de login) y `POST /context/prompt` se rechazan. Tools nuevas: `gxbrain_login`, `gxbrain_login_status`, `gxbrain_whoami`, `gxbrain_logout`.
- Punto de extensión `ILoginObserver` (inicio y cierre de sesión), sin implementación de red.

## 0.1.0.1837 - 0.1.0.1842

- Patrones/WorkWithPlus (solo lectura): `list_pattern_instances`, `get_pattern_instance`, `get_generated_objects_for_instance`, `get_instance_for_generated_object`, `get_pattern_definition`. El rol del objeto generado se toma de la configuración del patrón en la KB (`roleSource=settings`) y, si no está, de la plantilla de nombre.
- Contexto del chat: si el objeto en foco es generado por un patrón o es padre de una instancia, se agrega un bloque con patrón, instancia, rol y objetos generados (tope 8 KB).
- Los planes validados por clientes externos (Claude Code, opencode) ya no se borran cuando el usuario escribe en el chat de GeneXus.

## 0.1.0.1836

- El selector de tonos queda ordenado alfabéticamente, con "Normal" primero.

## 0.1.0.1835

- El temporal del DryRun conserva las variables auto-definidas (`idIsAutoDefinedVariable`). Antes GeneXus las borraba al guardar y el source fallaba con `src0294 Unknown function`.
- Las variables que se pierden al guardar el temporal se informan en `notCopied`.

## 0.1.0.1833

- Logs de diagnóstico del DryRun (`DryRunEngine.Diagnostics.cs`) y de `copy_variables` (`CopyVariablesTool`).

## 0.1.0.1832

- Las frases de "pensando" se piden en una sesión propia. Antes aparecían como respuesta en el chat.

## 0.1.0.1831

- `opencode serve` ahora lleva contraseña: OpenCode 2.x exige `OPENCODE_SERVER_PASSWORD` y sin ella todo respondía 401 (`OpenCodeServeRunner`).
- Un 401 del serve ya no marca al modelo como no disponible.

## 0.1.0.1830

- Nueva tool interna `copy_variables` (no expuesta por MCP): siembra las variables del objeto real en el temporal del DryRun.
- `get_variables_part` devuelve `isCollection`, `typeName`, `sdtName` y `typeModule`.
- El filtro de modelos gratis se activa al iniciar (`FreeModelHealthChecker`) y cambia automáticamente de modelo si el elegido falla.

## 0.1.0.1828 - 0.1.0.1829

- Carga de conocimiento: `depends_on` y menciones en `KnowledgeLoader`, tope de 60000 caracteres con `KnowledgeBudget`/`KnowledgeTrimmer` y alias de tipos.
- RAG y skills corregidos con los nombres reales de los parámetros de las tools.
- Skill `genexus-gxtools.md` reescrito para clientes externos (Claude Code y otros clientes MCP).
- Leyes (`GxBrainLaws`) alineadas al flujo real de escritura.
- Textos sin voseo.

## 0.1.0.1823 - 0.1.0.1827

- Toolbar del chat reordenada.
- Modelos ordenados: grupo Free primero y luego por proveedor.
- Migración a la API de OpenCode 2.x (`OpenCodeHttpClient*`, `OpenCodeLocator`).
- Descripción de `update_variable` corregida.
- Nombres temporales largos en el DryRun (`TempNameBuilder`).

## 0.1.0.1822

Correcciones de los issues de GitHub #4 a #11:

- #4: la Documentation del objeto no se escribía (`DocumentationPart` no estaba habilitada y los errores se descartaban). Ahora se lee y escribe con el SDK y se informa el resultado real.
- #5: política de escritura de agentes unificada (`AgentWritePolicy`): un agente activo escribe sin aprobación, pero solo con una lista única de tools y solo sobre el objeto que lo disparó. Matriz en `doc/agent-write-policy.md`.
- #6: la consulta de existencia de objetos es tri-estado (existe / no existe / desconocido) y un resultado desconocido produce una advertencia no bloqueante.
- #7: el prevalidador usa los nombres reales de parámetros (`rule`, `eventName`/`eventCode`) y envía `code` y `pendingVariables` a `validate_part_syntax`.
- #8: la validación por bloque ya no borra todos los errores bloqueantes; solo elimina los de referencia de la misma acción.
- #9: la tarjeta del agente informa el resultado real por acción (aplicada, sin cambios, fallida, reencolada) en vez de un mensaje fijo de "solo comentario".
- #10: tras el flush en vivo, el agente ya no sale sin procesar las acciones restantes (`resp.Actions`).
- #11: `OpenCodeLocator` encuentra OpenCode 2.x (`@opencode/cli`); el panel muestra el motivo cuando no hay modelos, con botón Reintentar, y `opencode models` se ejecuta una sola vez al abrir el panel.
