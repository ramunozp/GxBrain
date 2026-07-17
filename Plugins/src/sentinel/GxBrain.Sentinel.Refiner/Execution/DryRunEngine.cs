using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Core.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    /// <summary>
    /// Valida las actions contra la KB real ANTES de aplicarlas (plan §5). Corre antes que Sentinel.
    /// Nivel barato (en memoria, sin persistir): create → temporary=true; código → validate_part_syntax.
    /// Orquesta tools existentes; no toca el SDK directo.
    /// </summary>
    public class DryRunEngine
    {
        private static readonly GxLogger Log = GxLogger.For<DryRunEngine>();

        private readonly IGxToolsWrapper _tools;
        private readonly HashSet<string> _knownToolNames;

        // Un lock por nombre de temporal — serializa validaciones concurrentes sobre el MISMO objeto
        // (ver comentario en ValidateStrong). ConcurrentDictionary en vez de un lock global: validar
        // 'GxBTemp_Factura' no debe esperar a que termine una validación de 'GxBTemp_ViajeDespacho'.
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> _tempLocks =
            new System.Collections.Concurrent.ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        private object GetTempLock(string tempName) => _tempLocks.GetOrAdd(tempName, _ => new object());

        public DryRunEngine(IGxToolsWrapper tools)
        {
            _tools = tools ?? throw new ArgumentNullException(nameof(tools));
            _knownToolNames = new HashSet<string>(_tools.GetAvailableToolNames() ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
        }

        private const string TempPrefix = "GxBTemp_";

        // Tipos primitivos que add_variable acepta directamente.
        private static readonly HashSet<string> PrimitiveTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "VarChar", "Numeric", "Date", "DateTime", "Boolean", "GUID", "Character", "LongVarChar", "Integer", "SmallInt", "BigInt" };

        // Variables implícitas de GeneXus: TODO objeto las trae automáticamente al crearse, así que
        // add_variable siempre falla con "ya existe" al intentar copiarlas al temporal — no son parte
        // real de las variables del usuario, no hace falta ni intentarlo (evita ruido de log inútil).
        private static readonly HashSet<string> ImplicitVariables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Today", "Time", "Pgmname", "Pgmdesc", "Page", "Line", "Output", "Errmsg", "ErrCod", "ErrCnt", "ErrViewCall" };

        /// <summary>
        /// DryRun FUERTE: crea objetos temporales y aplica TODO el plan sobre ellos (create + adds +
        /// set_part_content + Save → validación real de GeneXus). Borra los temporales al finalizar.
        /// Agrupa actions por objectName para soportar planes de creación Y modificación.
        /// Para planes de MODIFICACIÓN (sin create_object), siembra el temporal con las variables
        /// existentes del objeto real antes de aplicar los cambios del plan.
        /// Si no se puede determinar el objectType de un grupo, cae a validación barata para ese grupo.
        /// </summary>
        public DryRunResult ValidateStrong(SessionContext session, IEnumerable<ToolCallEntry> actions)
        {
            var list = actions?.ToList() ?? new List<ToolCallEntry>();
            var result   = new DryRunResult { DryRunNivel = "fuerte" };

            // Agrupar actions por objectName. Sin objectName → huérfanas.
            var groupActions = new Dictionary<string, List<ToolCallEntry>>();
            var groupTypes   = new Dictionary<string, string>();
            var orphans      = new List<ToolCallEntry>();

            foreach (var a in list)
            {
                var objName = GetParam(a, "objectName");
                if (string.IsNullOrWhiteSpace(objName))
                {
                    orphans.Add(a);
                    continue;
                }

                if (!groupActions.ContainsKey(objName))
                {
                    groupActions[objName] = new List<ToolCallEntry>();
                    groupTypes[objName] = null;
                }
                groupActions[objName].Add(a);

                var atype = GetParam(a, "objectType");
                if (!string.IsNullOrWhiteSpace(atype))
                    groupTypes[objName] = groupTypes[objName] ?? atype;
            }

            foreach (var objName in groupActions.Keys)
            {
                var objType       = groupTypes[objName];
                var groupList     = groupActions[objName];

                if (string.IsNullOrWhiteSpace(objType))
                {
                    // Sin type explícito en las actions: resolverlo contra la KB real ANTES de caer al
                    // nivel barato — sin esto, CUALQUIER plan que omita 'objectType' (común, el modelo
                    // no siempre lo manda) caía siempre a la validación barata, que para SourcePart
                    // (Procedure) es solo "¿el código no está vacío?" — NO valida sintaxis real. Bug real,
                    // reproducido: código con "If ... then" (inválido en GeneXus) pasó como "0 errores" y
                    // recién GeneXus lo rechazó al guardar de verdad, después de que el usuario ya había
                    // aprobado el plan. El nivel barato queda SOLO para objetos que de verdad no existen
                    // todavía y no se están creando en este mismo plan (ahí no hay nada que resolver).
                    objType = ResolveExistingObjectType(objName, session);
                    if (string.IsNullOrWhiteSpace(objType))
                    {
                        var cheap = Validate(session, groupList);
                        foreach (var err in cheap.Errores) result.Errores.Add(err);
                        continue;
                    }
                }

                var tempName = TempPrefix + objName;
                bool created = false;
                bool isModification = !groupList.Any(a =>
                    string.Equals(ToolNameNormalizer.Normalize(a.Tool), "create_object", StringComparison.OrdinalIgnoreCase));
                // Bug real, reproducido (Proveedor/ProveedorId): a diferencia de los objetos (Procedure,
                // WebPanel, etc.), los atributos de Transaction/BC son GLOBALES a la KB — add_transaction_
                // attribute los crea con su nombre REAL definitivo (RemapName solo remapea 'objectName',
                // nunca 'attributeName'), aunque el objeto que los recibe sea el temporal GxBTemp_. El
                // DryRun terminaba dejando el atributo real "ProveedorId" creado y huérfano en la KB —
                // la limpieza de abajo solo borraba el atributo llave auto-generado "{tempName}Id", no
                // los agregados explícitamente por el plan. Cuando la aplicación real intentaba crear ese
                // mismo atributo, ya existía (creado por SU PROPIO DryRun) y fallaba. Se trackean acá los
                // atributos realmente CREADOS (no los que ya existían) para borrarlos al final, igual que
                // se borra el objeto temporal.
                var createdAttrNames = new List<string>();

                // Bug real, reproducido (Factura/LineaSubtotal): un plan que CREA un atributo nuevo y lo
                // usa en la MISMA rule (ej. add_transaction_attribute 'LineaSubtotal' + add_rule
                // "LineaSubtotal = Cantidad * PrecioUnitario;") fallaba SIEMPRE en el DryRun, aunque el
                // plan fuera perfecto — el atributo se crea en el temporal con nombre prefijado
                // (GxBTemp_LineaSubtotal, ver más abajo) pero el texto de la rule sigue diciendo
                // 'LineaSubtotal' sin prefijo, así que GeneXus no lo encuentra en el objeto temporal
                // (src0265 'Invalid attribute') — un error de la VALIDACIÓN, no del plan. Sentinel entraba
                // a "corregir" una rule que ya estaba bien, agotaba los 5 ciclos y el plan nunca se
                // aplicaba. Se trackea acá el mapeo nombre-real→nombre-temporal para reescribir las
                // referencias dentro del código de las acciones siguientes del mismo grupo.
                var attrRenameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                // Bug real, el MÁS repetido de todo el historial del proyecto (151 ocurrencias en 11 días
                // de log): dos ValidateStrong concurrentes sobre el MISMO objeto (ej. un reintento de
                // Sentinel disparado mientras el intento anterior todavía no terminó de limpiar su propio
                // temporal) colisionan sobre el mismo 'tempName' — uno crea, el otro lo encuentra "already
                // exists", o uno borra el temporal que el otro seguía usando a mitad de validación. Sin
                // este lock, CleanupResidualTemp() de arriba (limpieza proactiva) no alcanza: limpia ANTES
                // de crear, pero no protege contra una segunda corrida empezando en el medio. Serializar
                // por tempName convierte la carrera en una cola — la segunda validación simplemente espera
                // a que la primera termine y limpie, en vez de pisarla.
                lock (GetTempLock(tempName))
                {
                try
                {
                    var createAction = groupList.FirstOrDefault(a =>
                        string.Equals(ToolNameNormalizer.Normalize(a.Tool), "create_object", StringComparison.OrdinalIgnoreCase));
                    var desc = GetParam(createAction, "description") ?? $"{objType} para {objName}";
                    var createPars = new Dictionary<string, object>
                    {
                        { "objectName", tempName },
                        { "objectType", objType },
                        { "description", desc }
                    };

                    // Bug real, reproducido (Factura, 2026-07-15): un residuo de un ciclo anterior (el
                    // objeto temporal se borró bien, pero su atributo clave AUTO-GENERADO no) deja un
                    // atributo GLOBAL huérfano (ej. 'GxBTemp_FacturaId') que bloquea CUALQUIER intento
                    // futuro de crear el mismo temporal — GeneXus rechaza el auto-atributo clave por
                    // colisión de nombre. El reintento reactivo de abajo solo borraba el OBJETO, nunca
                    // el atributo, así que fallaba IDÉNTICO ciclo tras ciclo (Sentinel agotaba los 5 sin
                    // ninguna chance real). Limpieza proactiva ANTES de intentar crear: arrancar de un
                    // estado limpio en vez de reaccionar recién después del error.
                    CleanupResidualTemp(tempName, objType, session);

                    var cr = _tools.Invoke("create_object", createPars, session);
                    if (!cr.Success && cr.Error != null
                        && cr.Error.IndexOf("already exists", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        // Segunda chance: la limpieza proactiva de arriba pudo no reflejarse a tiempo en
                        // el diccionario de la KB (timing del SDK), o el residuo es de una corrida en
                        // paralelo que terminó justo ahora. Antes esto le pedía al MODELO que lo
                        // arreglara escribiendo mejor código — imposible, el mensaje ni siquiera hablaba
                        // de código ("bórrelo manualmente desde el IDE").
                        Log.Warn($"[DryRun] Temporal '{tempName}' ya existe tras limpieza proactiva — reintentando una vez más.");
                        CleanupResidualTemp(tempName, objType, session);
                        cr = _tools.Invoke("create_object", createPars, session);
                    }

                    if (!cr.Success)
                    {
                        result.Errores.Add($"Temporal {objType}:{objName}: {SanitizeTempName(cr.Error, tempName, objName)}");
                        continue;
                    }
                    created = true;

                    // Para planes de modificación: copiar el estado actual del objeto real al temporal
                    // antes de aplicar el plan, para que GeneXus valide contra el estado real completo.
                    if (isModification)
                        SeedTemporaryWithExistingState(tempName, objType, objName, session);

                    var orderedActions = OrderActionsForValidation(groupList);
                    foreach (var a in orderedActions)
                    {
                        var tool = ToolNameNormalizer.Normalize(a.Tool);
                        if (string.Equals(tool, "create_object", StringComparison.OrdinalIgnoreCase))
                            continue;   // ya se creó arriba
                        // restore_object tiene efecto PERMANENTE y real (importa un XPZ con overwrite=true
                        // y marca una fila de la papelera como restaurada) — no es código a validar contra
                        // GeneXus. Invocarla acá contra el objeto temporal (RemapName la apunta a
                        // 'GxBTemp_<nombre>') restauraba de verdad basura de la papelera (residuos
                        // GxBTemp_ de corridas anteriores) en cada re-validación del plan, consumiendo esas
                        // filas — bug real, reproducido: 4 restauraciones reales por error, el objeto que
                        // el usuario pidió restaurar nunca se tocó. restore_object no necesita simulación:
                        // se trata como create_object, se saltea acá y se ejecuta directo al aplicar.
                        if (string.Equals(tool, "restore_object", StringComparison.OrdinalIgnoreCase))
                            continue;
                        var pars = RemapName(a.Parameters, objName, tempName);
                        // Reescribe referencias a atributos ya renombrados (ver attrRenameMap arriba)
                        // dentro del código de ESTA acción (rule/eventCode/content), ANTES de aplicar el
                        // prefijo del atributo que esta misma acción pueda estar creando.
                        pars = RemapAttributeReferences(pars, attrRenameMap);
                        // Bug real, reproducido (Proveedor/ProveedorNombre/ProveedorRUC): los atributos que
                        // el plan crea de cero durante este DryRun quedaban con su nombre REAL (final) todo
                        // el rato que dura la validación — RemapName solo tocaba 'objectName', nunca
                        // 'attributeName'. Un atributo global con nombre real, aunque sea unos milisegundos,
                        // es visible/colisionable para cualquier otra validación en paralelo. Se prefija
                        // también el nombre del atributo con GxBTemp_, igual que el objeto — pero SOLO
                        // cuando 'dataType' viene presente (atributo nuevo); si no trae dataType, es una
                        // referencia a un atributo global YA EXISTENTE que hay que dejar tal cual (leerlo,
                        // no crear un duplicado temporal que no existe).
                        if (string.Equals(tool, "add_transaction_attribute", StringComparison.OrdinalIgnoreCase)
                            && pars.TryGetValue("dataType", out var dt) && dt != null && !string.IsNullOrWhiteSpace(dt.ToString())
                            && pars.TryGetValue("attributeName", out var an) && an != null && !string.IsNullOrWhiteSpace(an.ToString()))
                        {
                            var realAttrName = an.ToString();
                            pars["attributeName"] = TempPrefix + realAttrName;
                            attrRenameMap[realAttrName] = TempPrefix + realAttrName;
                        }
                        var r = _tools.Invoke(tool, pars, session);
                        if (!r.Success)
                        {
                            result.Errores.Add($"{objType}:{objName}: {SanitizeTempName(r.Error, tempName, objName)}");
                            break;
                        }
                        // Atributo global creado de verdad (no uno que ya existía) — anotarlo para
                        // borrarlo en la limpieza. Solo si 'attributeCreated'=true: uno preexistente
                        // NO se toca, sería borrar datos reales del usuario.
                        if (string.Equals(tool, "add_transaction_attribute", StringComparison.OrdinalIgnoreCase) && r.Data != null)
                        {
                            try
                            {
                                var jo = r.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(r.Data));
                                if (jo.Value<bool?>("attributeCreated") == true)
                                {
                                    var createdAttrName = jo.Value<string>("attributeName");
                                    if (!string.IsNullOrWhiteSpace(createdAttrName))
                                        createdAttrNames.Add(createdAttrName);
                                }
                            }
                            catch (Exception ex) { Log.Warn($"[DryRun] No se pudo leer attributeCreated de add_transaction_attribute: {ex.Message}"); }
                        }
                    }
                }
                catch (Exception ex)
                {
                    result.Errores.Add($"DryRun '{objName}': {SanitizeTempName(ex.Message, tempName, objName)}");
                }
                finally
                {
                    if (created)
                    {
                        try
                        {
                            _tools.Invoke("delete_object", new Dictionary<string, object>
                            {
                                { "objectName", tempName },
                                { "objectType", objType },
                                { "confirm", true },
                                { "skipRecycleBin", true }
                            }, session);
                        }
                        catch (Exception ex) { Log.Warn("[DryRun] No se pudo borrar temporal '" + tempName + "': " + ex.Message); }

                        // Transaction/BC auto-generan su atributo llave "{tempName}Id" al crearse (ver
                        // CreateObjectTool — se intentó sacar este auto-atributo pero GeneXus rechaza el
                        // Save() de una Transaction sin ningún atributo, así que se mantiene). delete_object
                        // del objeto NO lo borra en cascada (queda huérfano en el diccionario de la KB).
                        // Limpieza explícita, best-effort.
                        if (string.Equals(objType, "Transaction", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(objType, "BC", StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                var delAttr = _tools.Invoke("delete_object", new Dictionary<string, object>
                                {
                                    { "objectName", tempName + "Id" },
                                    { "objectType", "Attribute" },
                                    { "confirm", true },
                                    { "skipRecycleBin", true }
                                }, session);
                                if (delAttr != null && delAttr.Success)
                                    Log.Info($"[DryRun] Atributo llave residual '{tempName}Id' limpiado.");
                            }
                            catch (Exception ex) { Log.Warn("[DryRun] No se pudo borrar atributo llave residual '" + tempName + "Id': " + ex.Message); }
                        }

                        // Atributos globales creados de verdad por add_transaction_attribute durante este
                        // DryRun (nombre real, no temporal — ver comentario donde se llenan createdAttrNames).
                        // Sin esto quedaban huérfanos en la KB y colisionaban con la aplicación real del
                        // mismo plan (bug reproducido: "Attribute 'ProveedorId' already exists").
                        foreach (var createdAttrName in createdAttrNames)
                        {
                            try
                            {
                                var delCreatedAttr = _tools.Invoke("delete_object", new Dictionary<string, object>
                                {
                                    { "objectName", createdAttrName },
                                    { "objectType", "Attribute" },
                                    { "confirm", true },
                                    { "skipRecycleBin", true }
                                }, session);
                                if (delCreatedAttr != null && delCreatedAttr.Success)
                                    Log.Info($"[DryRun] Atributo '{createdAttrName}' (creado por este DryRun) limpiado.");
                                else
                                    Log.Warn($"[DryRun] No se pudo limpiar atributo '{createdAttrName}': {delCreatedAttr?.Error}");
                            }
                            catch (Exception ex) { Log.Warn($"[DryRun] No se pudo borrar atributo '{createdAttrName}': {ex.Message}"); }
                        }
                    }
                }
                }   // fin lock (GetTempLock(tempName))
            }

            // Acciones sin objectName (huérfanas) → nivel barato
            if (orphans.Count > 0)
            {
                var cheap = Validate(session, orphans);
                foreach (var err in cheap.Errores) result.Errores.Add(err);
            }

            result.Executable = result.Errores.Count == 0;
            Log.Info($"[DryRun fuerte] ejecutable={result.Executable}, errores={result.Errores.Count}.");
            return result;
        }

        // Borra, best-effort, cualquier residuo del temporal ANTES de intentar crearlo: el objeto en sí
        // y, si es Transaction/BC, su atributo clave auto-generado ("{tempName}Id" — GLOBAL a la KB,
        // sobrevive aunque el objeto que lo generó ya se haya borrado). Silencioso ante "no existe": es
        // el caso normal (no había nada que limpiar). Solo tempName/tempName+"Id" con prefijo GxBTemp_ —
        // nunca toca un objeto o atributo real del usuario.
        private void CleanupResidualTemp(string tempName, string objType, SessionContext session)
        {
            try
            {
                _tools.Invoke("delete_object", new Dictionary<string, object>
                {
                    { "objectName", tempName },
                    { "objectType", objType },
                    { "confirm", true },
                    { "skipRecycleBin", true }
                }, session);
            }
            catch (Exception ex) { Log.Warn($"[DryRun] CleanupResidualTemp: no se pudo borrar '{tempName}' ({objType}): {ex.Message}"); }

            if (string.Equals(objType, "Transaction", StringComparison.OrdinalIgnoreCase)
                || string.Equals(objType, "BC", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    _tools.Invoke("delete_object", new Dictionary<string, object>
                    {
                        { "objectName", tempName + "Id" },
                        { "objectType", "Attribute" },
                        { "confirm", true },
                        { "skipRecycleBin", true }
                    }, session);
                }
                catch (Exception ex) { Log.Warn($"[DryRun] CleanupResidualTemp: no se pudo borrar atributo llave residual '{tempName}Id': {ex.Message}"); }
            }
        }

        // Parts de código por tipo de objeto. WebForm/Form/SDTPart/TablePart se omiten:
        // son partes de estructura/layout compleja que no afectan la validación de código.
        private static readonly Dictionary<string, string[]> CodePartsByType =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Procedure",    new[] { "SourcePart", "RulesPart" } },
            { "DataProvider", new[] { "SourcePart", "RulesPart" } },
            { "Report",       new[] { "SourcePart", "RulesPart" } },
            { "Transaction",  new[] { "RulesPart", "EventsPart" } },
            { "WebPanel",     new[] { "RulesPart", "EventsPart" } },
            { "Panel",        new[] { "RulesPart", "EventsPart" } },
            { "BC",           new[] { "RulesPart", "EventsPart" } },
        };

        // Tool de lectura por nombre de Part.
        private static readonly Dictionary<string, string> ReadToolByPart =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "SourcePart", "get_source_part" },
            { "RulesPart",  "get_rules_part"  },
            { "EventsPart", "get_events_part" },
        };

        // Copia el estado actual (variables + parts de código) del objeto real al temporal,
        // para que GeneXus valide el plan contra el estado completo del objeto, no contra uno vacío.
        private void SeedTemporaryWithExistingState(string tempName, string objType, string realObjName, SessionContext session)
        {
            // 1. Variables (primitivas y basadas en atributo)
            try
            {
                var r = _tools.Invoke("get_variables_part", new Dictionary<string, object>
                {
                    { "objectName", realObjName },
                    { "objectType", objType }
                }, session);

                if (r.Success && r.Data != null)
                {
                    var jo   = r.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(r.Data));
                    var vars = jo["variables"] as JArray;
                    int seeded = 0;

                    if (vars != null)
                    {
                        foreach (JObject v in vars)
                        {
                            var varName     = v.Value<string>("name");
                            var dataType    = v.Value<string>("dataType");
                            var length      = v.Value<int?>("length");
                            var basedOnAttr = v.Value<string>("basedOnAttribute");

                            if (string.IsNullOrWhiteSpace(varName)) continue;
                            if (ImplicitVariables.Contains(varName)) continue;   // ya existe siempre, no copiar

                            var pars = new Dictionary<string, object>
                            {
                                { "objectName",  tempName },
                                { "objectType",  objType  },
                                { "variableName", varName },
                                { "description", "variable existente copiada para validación" },
                                // Bug real, catastrófico, reproducido: add_variable exige 'columnTitle'
                                // y este seed nunca lo mandaba — TODAS las variables fallaban al
                                // copiarse, siempre, así que el objeto temporal de validación quedaba
                                // vacío de variables en TODA modificación. El temporal es descartable
                                // (nunca lo ve un usuario), así que el nombre de la variable alcanza.
                                { "columnTitle", varName }
                            };

                            if (!string.IsNullOrWhiteSpace(basedOnAttr))
                                pars["basedOnAttribute"] = basedOnAttr;
                            else if (!string.IsNullOrWhiteSpace(dataType) && PrimitiveTypes.Contains(dataType))
                            {
                                pars["dataType"] = dataType;
                                if (length.HasValue && length.Value > 0) pars["length"] = length.Value;
                            }
                            else
                            {
                                // SDT u otro tipo complejo: se omite (necesitaría LinkSdtType, no solo
                                // dataType/length) — pero se avisa, para no perder de vista qué variables
                                // reales quedaron afuera del temporal de validación.
                                Log.Warn($"[DryRun] SeedTemp '{tempName}': variable '&{varName}' con tipo '{dataType}' no copiada (no es primitivo ni basado en atributo).");
                                continue;
                            }

                            var addResult = _tools.Invoke("add_variable", pars, session);
                            if (addResult.Success)
                                seeded++;
                            else
                                // Bug real, reproducido: una variable real que no se pudo copiar al
                                // temporal se perdía en silencio — el DryRun seguía "probando" contra
                                // un objeto incompleto sin que nadie se enterara, y Sentinel terminaba
                                // "corrigiendo" con un add_variable que después chocaba porque la
                                // variable SÍ existía en el objeto real (duplicada).
                                Log.Warn($"[DryRun] SeedTemp '{tempName}': no se pudo copiar variable '&{varName}' ({dataType}): {addResult.Error}");
                        }
                    }
                    Log.Debug($"[DryRun] SeedTemp '{tempName}': {seeded} variables copiadas de '{realObjName}'.");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] SeedTemp '{tempName}': error copiando variables: {ex.Message}");
            }

            // 2. Estructura de niveles (Table): el temporal nace con un solo nivel (creado por
            // create_object). Si el objeto real tiene sub-niveles (ej. Factura → Líneas), cualquier
            // acción del plan que apunte a un levelIndex>0 fallaba con "Nivel X no existe" aunque el
            // plan fuera correcto — bug real, reproducido (Factura/Líneas, cálculo de Subtotal).
            if (string.Equals(objType, "Transaction", StringComparison.OrdinalIgnoreCase)
                || string.Equals(objType, "BC", StringComparison.OrdinalIgnoreCase))
            {
                SeedTransactionLevels(tempName, objType, realObjName, session);
            }

            // 3. Parts de código (SourcePart, RulesPart, EventsPart según tipo)
            if (!CodePartsByType.TryGetValue(objType ?? "", out var parts)) return;

            foreach (var partName in parts)
            {
                if (!ReadToolByPart.TryGetValue(partName, out var readTool)) continue;
                try
                {
                    var rp = _tools.Invoke(readTool, new Dictionary<string, object>
                    {
                        { "objectName", realObjName },
                        { "objectType", objType }
                    }, session);

                    if (!rp.Success || rp.Data == null) continue;

                    // El contenido viene en el campo "source", "rules" o "events" según la tool.
                    var joP = rp.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(rp.Data));
                    var content = joP.Value<string>("source")
                               ?? joP.Value<string>("rules")
                               ?? joP.Value<string>("events")
                               ?? joP.Value<string>("content");

                    if (string.IsNullOrWhiteSpace(content)) continue;

                    _tools.Invoke("set_part_content", new Dictionary<string, object>
                    {
                        { "objectName", tempName },
                        { "objectType", objType  },
                        { "partName",   partName  },
                        { "content",    content   }
                    }, session);

                    Log.Debug($"[DryRun] SeedTemp '{tempName}': {partName} copiado de '{realObjName}'.");
                }
                catch (Exception ex)
                {
                    Log.Warn($"[DryRun] SeedTemp '{tempName}': error copiando {partName}: {ex.Message}");
                }
            }
        }

        // Clona los sub-niveles del objeto real (con su atributo clave) al temporal, y los atributos
        // ya existentes de cada nivel (raíz incluida) — sin 'dataType', add_transaction_attribute
        // reutiliza el atributo global real en vez de crear uno nuevo, así reglas que lo referencien
        // (ej. Subtotal = Cantidad * Precio) validan contra un temporal completo. Solo corre si el
        // objeto real tiene más de un nivel: para Transactions simples (caso más común) no cambia nada,
        // se preserva el comportamiento anterior.
        private void SeedTransactionLevels(string tempName, string objType, string realObjName, SessionContext session)
        {
            try
            {
                var lr = _tools.Invoke("get_transaction_levels", new Dictionary<string, object>
                {
                    { "objectName", realObjName },
                    { "objectType", objType }
                }, session);
                if (!lr.Success || lr.Data == null) return;

                var loJ = lr.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(lr.Data));
                var levels = loJ["levels"] as JArray;
                if (levels == null || levels.Count <= 1) return;   // solo raíz, nada que clonar

                for (int idx = 0; idx < levels.Count; idx++)
                {
                    var levelName = levels[idx].Value<string>("levelName");

                    var ar = _tools.Invoke("get_transaction_attributes", new Dictionary<string, object>
                    {
                        { "objectName", realObjName },
                        { "objectType", objType },
                        { "levelIndex", idx }
                    }, session);
                    if (!ar.Success || ar.Data == null) continue;

                    var aoJ  = ar.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(ar.Data));
                    var attrs = aoJ["attributes"] as JArray ?? new JArray();
                    var keyAttr = attrs.FirstOrDefault(a => a.Value<bool>("isPrimaryKey"));

                    if (idx == 0)
                    {
                        // Raíz: el temporal ya tiene su propia clave auto-generada (create_object) —
                        // solo hace falta agregar los atributos NO clave del objeto real.
                        foreach (var a in attrs)
                        {
                            if (a.Value<bool>("isPrimaryKey")) continue;
                            SeedExistingAttribute(tempName, objType, idx, a, session);
                        }
                        continue;
                    }

                    // Sub-nivel: no existe todavía en el temporal — crearlo con su atributo clave real.
                    if (keyAttr == null)
                    {
                        Log.Warn($"[DryRun] SeedTemp '{tempName}': nivel '{levelName}' sin atributo clave detectable — no se pudo clonar.");
                        continue;
                    }
                    var keyName = keyAttr.Value<string>("name");

                    var addLevel = _tools.Invoke("add_transaction_level", new Dictionary<string, object>
                    {
                        { "objectName", tempName },
                        { "objectType", objType },
                        { "levelName", levelName },
                        { "keyAttributeName", keyName },
                        { "parentLevelIndex", idx - 1 },
                        { "description", $"Nivel {levelName} copiado para validación" }
                    }, session);
                    if (!addLevel.Success)
                    {
                        Log.Warn($"[DryRun] SeedTemp '{tempName}': no se pudo clonar nivel '{levelName}': {addLevel.Error}");
                        continue;
                    }

                    foreach (var a in attrs)
                    {
                        if (string.Equals(a.Value<string>("name"), keyName, StringComparison.OrdinalIgnoreCase)) continue;
                        SeedExistingAttribute(tempName, objType, idx, a, session);
                    }
                }

                Log.Debug($"[DryRun] SeedTemp '{tempName}': {levels.Count - 1} sub-nivel(es) clonado(s) de '{realObjName}'.");
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] SeedTemp '{tempName}': error clonando niveles: {ex.Message}");
            }
        }

        // Agrega un atributo YA EXISTENTE en la KB real a un nivel del temporal. Sin 'dataType',
        // add_transaction_attribute busca el atributo global por nombre y lo reutiliza — no crea
        // uno nuevo, así que no hay riesgo de colisión con el atributo real.
        private void SeedExistingAttribute(string tempName, string objType, int levelIdx, JToken attrJson, SessionContext session)
        {
            var attrName = attrJson.Value<string>("name");
            if (string.IsNullOrWhiteSpace(attrName)) return;

            var r = _tools.Invoke("add_transaction_attribute", new Dictionary<string, object>
            {
                { "objectName", tempName },
                { "objectType", objType },
                { "attributeName", attrName },
                { "levelIndex", levelIdx },
                { "description", "atributo existente copiado para validación" },
                { "columnTitle", attrName }
            }, session);
            if (!r.Success)
                Log.Warn($"[DryRun] SeedTemp '{tempName}': no se pudo copiar atributo '{attrName}' a nivel {levelIdx}: {r.Error}");
        }

        // Prioridad de parts en set_part_content: SourcePart debe guardarse ANTES que RulesPart
        // para evitar que GeneXus rechace el estado intermedio (p.ej. RulesPart con parm() nuevo
        // referenciando una variable que el SourcePart viejo todavía no usa).
        private static readonly Dictionary<string, int> PartApplyOrder =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "SourcePart", 0 },
            { "EventsPart", 1 },
            { "RulesPart",  2 },
        };

        // Reordena acciones para DryRun: primero todo lo que no es set_part_content (en orden
        // original), luego los set_part_content en orden SourcePart → EventsPart → RulesPart.
        // Así GeneXus nunca valida un estado intermedio donde RulesPart referencia variables
        // o código que SourcePart todavía no tiene.
        private static List<ToolCallEntry> OrderActionsForValidation(List<ToolCallEntry> actions)
        {
            var nonParts = new List<ToolCallEntry>();
            var parts    = new List<ToolCallEntry>();

            foreach (var a in actions)
            {
                var tool = ToolNameNormalizer.Normalize(a.Tool ?? "");
                if (string.Equals(tool, "set_part_content", StringComparison.OrdinalIgnoreCase))
                    parts.Add(a);
                else
                    nonParts.Add(a);
            }

            parts.Sort((x, y) =>
            {
                var px = GetParam(x, "partName") ?? "";
                var py = GetParam(y, "partName") ?? "";
                int ox = PartApplyOrder.TryGetValue(px, out var vx) ? vx : 99;
                int oy = PartApplyOrder.TryGetValue(py, out var vy) ? vy : 99;
                return ox.CompareTo(oy);
            });

            var result = new List<ToolCallEntry>(nonParts.Count + parts.Count);
            result.AddRange(nonParts);
            result.AddRange(parts);
            return result;
        }

        // Resuelve el objectType real contra la KB cuando las actions no lo trajeron — así el DryRun
        // FUERTE (temp object + Save real) se puede usar en vez de caer siempre al nivel barato.
        // Devuelve null si el objeto no existe (caso legítimo: se está creando en este mismo plan y
        // 'create_object' sí trajo su propio objectType, o el nombre está mal).
        private string ResolveExistingObjectType(string objName, SessionContext session)
        {
            if (string.IsNullOrWhiteSpace(objName)) return null;
            try
            {
                var result = _tools.Invoke("check_object_exists",
                    new Dictionary<string, object> { { "objectName", objName } }, session);
                if (result?.Success != true || result.Data == null) return null;
                var jObj = JObject.FromObject(result.Data);
                if (jObj.Value<bool?>("exists") != true) return null;
                var resolved = jObj["objectType"]?.ToString();
                return string.IsNullOrEmpty(resolved) || string.Equals(resolved, "unknown", StringComparison.OrdinalIgnoreCase)
                    ? null : resolved;
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] ResolveExistingObjectType('{objName}'): {ex.Message}");
                return null;
            }
        }

        private static readonly System.Text.RegularExpressions.Regex TempPrefixPattern =
            new System.Text.RegularExpressions.Regex(
                System.Text.RegularExpressions.Regex.Escape(TempPrefix),
                System.Text.RegularExpressions.RegexOptions.Compiled);

        // Bug real, reproducido: los mensajes de error de GeneXus mencionan el nombre INTERNO del
        // temporal ("GxBTemp_P_CalculoSimple") — un detalle de implementación que el modelo nunca
        // debería ver. Al verlo, el modelo lo confundía con el objeto real y lo usaba como tal en su
        // corrección (ej. "crear GxBTemp_P_CalculoSimple"), lo que el sistema volvía a prefijar
        // ("GxBTemp_GxBTemp_P_CalculoSimple") — un choque de nombres que nunca podía resolverse,
        // quemando los 5 ciclos de Sentinel en loop. Sanear el nombre interno ANTES de que el error
        // llegue al modelo: que siempre vea el nombre real del objeto, nunca el temporal.
        //
        // Bug real, reproducido (Factura/IGxBTemp_Factura/GxBTemp_FacturaId): reemplazar solo el
        // tempName EXACTO del grupo actual no alcanza — un plan con varios grupos (Transaction +
        // su atributo llave residual + un índice) deja nombres GxBTemp_ de OTROS grupos sin sanear
        // en el mismo mensaje de error compuesto. El modelo los veía igual y los tomaba como objetos
        // reales faltantes, generando create_object con tipos inválidos ("Attribute", "Index") que
        // nunca pueden funcionar. Ahora se quita CUALQUIER ocurrencia del prefijo interno, sin
        // importar de qué grupo venga ni cuántas veces se haya duplicado.
        private static string SanitizeTempName(string text, string tempName, string realName)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return TempPrefixPattern.Replace(text, string.Empty);
        }

        // Reemplaza el objectName original por el temporal en los parámetros de una action.
        private static Dictionary<string, object> RemapName(Dictionary<string, object> pars, string origName, string tempName)
        {
            var copy = pars != null ? new Dictionary<string, object>(pars) : new Dictionary<string, object>();
            foreach (var key in new[] { "objectName", "newObjectName", "targetObject" })
            {
                if (copy.TryGetValue(key, out var v) && v != null &&
                    string.Equals(v.ToString(), origName, StringComparison.OrdinalIgnoreCase))
                    copy[key] = tempName;
            }
            return copy;
        }

        // Claves de parámetro que llevan código GeneXus (rule/evento/part) donde una referencia a
        // atributo aparece INCRUSTADA en texto libre — necesitan reemplazo por regex con \b.
        private static readonly string[] CodeBearingParamKeys = { "rule", "eventCode", "content" };

        // Claves de parámetro cuyo VALOR ES, completo, un nombre de atributo (no texto libre) —
        // keyAttributeName (add_transaction_level), definedByAttribute (add_dataselector_condition),
        // basedOnAttribute (add_variable/add_sdt_item). Reemplazo exacto, no regex.
        private static readonly string[] ExactAttributeRefKeys =
            { "keyAttributeName", "definedByAttribute", "basedOnAttribute" };

        // Claves de parámetro con una LISTA de nombres de atributo separados por coma —
        // columns (table_manage_index). Cada elemento se remapea por separado.
        private static readonly string[] CommaListAttributeRefKeys = { "columns" };

        // Reescribe, en TODOS los lugares donde puede aparecer una referencia a un atributo, los
        // nombres que este mismo DryRun ya prefijó con GxBTemp_ (ver attrRenameMap en ValidateStrong):
        // código incrustado (rule/eventCode/content), valor exacto (keyAttributeName/
        // definedByAttribute/basedOnAttribute) y listas separadas por coma (columns). En el fondo, todo
        // objeto/atributo que viaja al objeto temporal debe ajustarse a su nombre temporal en TODA
        // referencia — no solo en la Part donde se lo crea. Sin esto, un plan que crea un atributo y lo
        // usa en OTRA acción del mismo grupo (rule, nivel hijo, índice, condición de DataSelector, etc.)
        // falla siempre en el temporal: el atributo existe como 'GxBTemp_X' pero la referencia sigue
        // diciendo 'X' — un error de la VALIDACIÓN, no del plan real. \b evita reemplazos parciales
        // (ej. 'LineaSubtotal' dentro de 'LineaSubtotal2').
        private static Dictionary<string, object> RemapAttributeReferences(
            Dictionary<string, object> pars, Dictionary<string, string> attrRenameMap)
        {
            if (attrRenameMap == null || attrRenameMap.Count == 0) return pars;

            foreach (var key in CodeBearingParamKeys)
            {
                if (!pars.TryGetValue(key, out var v) || !(v is string code) || string.IsNullOrEmpty(code))
                    continue;

                var replaced = code;
                foreach (var kv in attrRenameMap)
                    replaced = System.Text.RegularExpressions.Regex.Replace(
                        replaced, $@"\b{System.Text.RegularExpressions.Regex.Escape(kv.Key)}\b", kv.Value);

                if (!string.Equals(replaced, code, StringComparison.Ordinal))
                    pars[key] = replaced;
            }

            foreach (var key in ExactAttributeRefKeys)
            {
                if (pars.TryGetValue(key, out var v) && v != null
                    && attrRenameMap.TryGetValue(v.ToString(), out var mapped))
                    pars[key] = mapped;
            }

            foreach (var key in CommaListAttributeRefKeys)
            {
                if (!pars.TryGetValue(key, out var v) || !(v is string list) || string.IsNullOrEmpty(list))
                    continue;

                var parts = list.Split(',')
                    .Select(c => attrRenameMap.TryGetValue(c.Trim(), out var mapped) ? mapped : c)
                    .ToArray();
                pars[key] = string.Join(",", parts);
            }

            return pars;
        }

        public DryRunResult Validate(SessionContext session, IEnumerable<ToolCallEntry> actions)
        {
            var result = new DryRunResult { DryRunNivel = "barato" };
            if (actions == null) return result;

            var list = actions.Where(a => a != null).ToList();
            // Variables que el MISMO plan declara (primitivas + SDT). Se pasan a validate_part_syntax como
            // 'pendingVariables' para validar el código contra el ESTADO FUTURO (con esas variables ya creadas).
            var pendingVars = BuildPendingVariablesJson(list);

            foreach (var action in list)
            {
                action.Tool = ToolNameNormalizer.Normalize(action.Tool);
                try
                {
                    var error = ValidateCheap(action, session, pendingVars);
                    if (!string.IsNullOrEmpty(error))
                    {
                        result.Errores.Add(error);
                        Log.Warn($"[DryRun] '{action.Tool}' no validó: {error}");
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"[DryRun] excepción validando '{action.Tool}': {ex.Message}");
                    // no se bloquea por una excepción del propio dry-run
                }
            }

            result.Executable = result.Errores.Count == 0;
            Log.Info($"[DryRun] Resultado: ejecutable={result.Executable}, errores={result.Errores.Count}.");
            return result;
        }

        private string ValidateCheap(ToolCallEntry a, SessionContext session, string pendingVars)
        {
            var objName = GetParam(a, "objectName");
            var objType = GetParam(a, "objectType");

            switch (a.Tool)
            {
                case "create_object":
                {
                    // temporary=true crea en memoria sin guardar → valida la creación sin tocar la KB.
                    var p = new Dictionary<string, object>(a.Parameters ?? new Dictionary<string, object>());
                    p["temporary"] = true;
                    var r = _tools.Invoke("create_object", p, session);
                    return r.Success ? null : $"Crear {objType}:{objName}: {r.Error}";
                }

                case "add_event":      return ValidateSyntax(a, GetParam(a, "eventCode"), objName, objType, session, pendingVars, "EventsPart");
                case "add_rule":       return ValidateSyntax(a, GetParam(a, "rule"),      objName, objType, session, pendingVars, "RulesPart");
                case "set_part_content": return ValidateSyntax(a, GetParam(a, "content"), objName, objType, session, pendingVars, GetParam(a, "partName"));

                // Sin validación de sintaxis aplicable en nivel barato, PERO igual hay que rechazar
                // tools que no existen — antes cualquier nombre desconocido (ej. una tool alucinada por
                // el LLM, como "question") pasaba en silencio por acá con Errores=0, y ese plan corrupto
                // se colaba como si estuviera validado (bug real, verificado en log). Si es una tool
                // real de GxBrain sin validación de sintaxis propia (add_variable, delete_object, etc.),
                // sigue sin bloquear; solo bloquea lo que ni siquiera está registrado.
                default:
                    if (!string.IsNullOrEmpty(a.Tool) && !_knownToolNames.Contains(a.Tool))
                        return $"Tool desconocida '{a.Tool}' — no es una tool real de GxBrain (posible alucinación del modelo).";
                    return null;
            }
        }

        private string ValidateSyntax(ToolCallEntry a, string code, string objName, string objType,
            SessionContext session, string pendingVars, string partName = null)
        {
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(objName))
                return null;

            var p = new Dictionary<string, object>
            {
                { "objectName", objName },
                { "code", code }
            };
            if (!string.IsNullOrEmpty(objType)) p["objectType"] = objType;
            if (!string.IsNullOrEmpty(partName)) p["partName"] = partName;
            // Validar contra el estado futuro: las variables que el plan declara (clave del bug de Messages).
            if (!string.IsNullOrWhiteSpace(pendingVars)) p["pendingVariables"] = pendingVars;

            var r = _tools.Invoke("validate_part_syntax", p, session);

            if (!r.Success)
            {
                // Si el objeto aún no existe (plan crea+modifica), validate_part_syntax no aplica acá:
                // esos planes se validan en ValidateStrong contra un temporal. No bloquear.
                var ferr = r.Error ?? string.Empty;
                if (ferr.IndexOf("no existe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    ferr.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    ferr.IndexOf("no encontrado", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Log.Debug($"[DryRun] validate_part_syntax omitido para '{objName}' (objeto inexistente aún).");
                    return null;
                }
                return $"{objType}:{objName}: {ferr}";
            }

            // La tool corrió OK: hay que LEER el resultado (isValid/hasErrors). Antes esto se ignoraba
            // (solo se miraba r.Success) → el DryRun NUNCA detectaba errores de sintaxis. Este es el agujero.
            if (!ResultIsValid(r.Data, out var errText))
                return $"{objType}:{objName}: {errText}";

            return null;
        }

        // Lee { isValid, hasErrors, errorText } del resultado de validate_part_syntax. Devuelve true si el
        // código es válido; si no, expone el error real de GeneXus. Si no se puede leer, no bloquea.
        private static bool ResultIsValid(object data, out string errText)
        {
            errText = null;
            if (data == null) return true;
            try
            {
                var jo = data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(data));
                bool isValid   = jo.Value<bool?>("isValid") ?? true;
                bool hasErrors = jo.Value<bool?>("hasErrors") ?? false;
                if (isValid && !hasErrors) return true;

                errText = jo.Value<string>("errorText");
                if (string.IsNullOrWhiteSpace(errText)) errText = jo.Value<string>("fullText");
                if (string.IsNullOrWhiteSpace(errText)) errText = "el código no es válido para GeneXus.";
                return false;
            }
            catch { return true; }   // si el resultado no es legible, no bloquear por el propio dry-run
        }

        // Arma el JSON de pendingVariables a partir de las acciones del plan que declaran variables:
        // add_variable (primitivas: dataType/length) y add_sdt_variable (SDT: sdtName/isCollection/sdtModule).
        private static string BuildPendingVariablesJson(List<ToolCallEntry> actions)
        {
            var arr = new JArray();
            foreach (var a in actions)
            {
                var tool = ToolNameNormalizer.Normalize(a?.Tool);
                bool isPrimitive = string.Equals(tool, "add_variable", StringComparison.OrdinalIgnoreCase);
                bool isSdt       = string.Equals(tool, "add_sdt_variable", StringComparison.OrdinalIgnoreCase);
                if (!isPrimitive && !isSdt) continue;

                var p = a.Parameters;
                if (p == null) continue;

                var varName = GetParam(a, "variableName");
                if (string.IsNullOrWhiteSpace(varName)) continue;

                var o = new JObject { ["variableName"] = varName };
                if (isSdt)
                {
                    var sdtName = GetParam(a, "sdtName");
                    if (!string.IsNullOrWhiteSpace(sdtName)) o["sdtName"] = sdtName;
                    var sdtModule = GetParam(a, "sdtModule");
                    if (!string.IsNullOrWhiteSpace(sdtModule)) o["sdtModule"] = sdtModule;
                    var isColl = GetParam(a, "isCollection");
                    if (!string.IsNullOrWhiteSpace(isColl) &&
                        bool.TryParse(isColl, out var ic)) o["isCollection"] = ic;
                }
                else
                {
                    var dataType = GetParam(a, "dataType");
                    if (!string.IsNullOrWhiteSpace(dataType)) o["dataType"] = dataType;
                    var len = GetParam(a, "length");
                    if (!string.IsNullOrWhiteSpace(len) && int.TryParse(len, out var li) && li > 0) o["length"] = li;
                }
                arr.Add(o);
            }
            return arr.Count == 0 ? null : arr.ToString(Formatting.None);
        }

        private static string GetParam(ToolCallEntry a, string key)
        {
            if (a == null || a.Parameters == null) return null;
            return a.Parameters.TryGetValue(key, out var v) ? v?.ToString() : null;
        }
    }
}
