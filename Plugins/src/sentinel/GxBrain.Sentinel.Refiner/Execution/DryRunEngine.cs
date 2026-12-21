using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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
    public partial class DryRunEngine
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

        // 7 caracteres (no 8, como el viejo "GxBTemp_") a propósito: BuildKbLimitsContextBlock
        // (KbToolBase.cs) le resta este largo al límite real de la KB que le informa al modelo,
        // para que el nombre YA le deje margen a este prefijo temporal sin necesidad de acortar
        // nada después. Si cambia esta constante, hay que ajustar la resta allá también — están
        // duplicadas a propósito (ver comentario en KbToolBase.DryRunTempPrefix).
        private const string TempPrefix = "GxBTmp_";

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
        /// 'previousResult': resultado de una corrida ANTERIOR de ValidateStrong sobre un plan
        /// relacionado (ej. el ciclo anterior de Sentinel corrigiendo el mismo plan). Los grupos cuyas
        /// acciones sean IDÉNTICAS a esa corrida anterior se saltean por completo — no se recrea ni se
        /// destruye su objeto temporal, se reusa el resultado ya conocido. Bug de performance real,
        /// reproducido (DespachoCamionWeb, 2026-07-18): Sentinel corrige UN objeto de un plan de tres,
        /// pero cada ciclo revalidaba los otros DOS desde cero (crear temporal + clonar variables/
        /// atributos/eventos + Save real + borrar todo), aunque no hubieran cambiado ni una coma.
        /// </summary>
        // Acciones "de metadata" (variables/atributos/niveles) — se aplican en la PASADA 1, contra
        // todos los objetos del plan, antes de que ninguno escriba código. Deliberadamente NO incluye
        // set_part_content/add_rule/add_event: eso es "código" y se aplica recién en la PASADA 2 (ver
        // comentario grande en ValidateStrong).
        private static readonly HashSet<string> MetadataTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "add_variable", "add_transaction_attribute", "add_transaction_level", "add_sdt_item", "add_sdt_variable" };

        // Estado de un grupo (objeto) que sobrevive entre la Pasada 1 y la Pasada 2 — antes vivía todo
        // en variables locales de un único bloque por-grupo; ahora el temporal queda vivo entre pasadas,
        // así que su estado tiene que sobrevivir también. Ver comentario grande en ValidateStrong.
        private sealed class GroupDryRunState
        {
            public string ObjType;
            public string TempName;
            public bool Created;
            public bool IsModification;
            public List<string> CreatedAttrNames = new List<string>();
            public bool SkipPassB;      // ya resuelto en Pasada 1 (cache/barato/creación fallida) — no tocar en Pasada 2 ni limpiar temporal
            public string ActionsHash;
            public int ErrorsBeforeGroup;
        }

        // Pedido explícito del usuario (2026-07-19): "si A -> B -> C, se debe crear C y GRABAR, luego B
        // y grabar, y finalmente A" — no alcanza con simular todo el plan junto en temporales con mapas
        // de renombre cruzados (frágil: si el LLM pierde la corrección entre reintentos de Sentinel, el
        // sistema termina "resolviendo" comentando código en vez de tener la dependencia real disponible
        // — bug real, reproducido con Camion.CamionReqInspeccion / ApruebaViaje el mismo día).
        //
        // Alcance de este mecanismo (deliberadamente acotado, ver justificación abajo): SOLO para
        // grupos que son un objeto YA EXISTENTE en la KB (sin create_object) cuyas acciones son
        // EXCLUSIVAMENTE add_transaction_attribute y/o update_object_property. Casos concretos:
        //   1. add_transaction_attribute: atributo nuevo en una Transaction existente, usado por el
        //      código de un Procedure nuevo del mismo plan — el bug real original.
        //   2. update_object_property (ej. BusinessComponent=true en una Transaction): mismo problema,
        //      reproducido 2026-07-19 con ApruebaViaje usando &var.Load()/.Success()/.Save() sobre
        //      'Camion' — GeneXus rechazó esos métodos porque la activación de BusinessComponent sobre
        //      la copia TEMPORAL de Camion no le "avisa" al código de OTRO objeto temporal que la
        //      referencia. Ambas tools son idempotentes (ver AddTransactionAttributeTool y
        //      UpdateObjectPropertyTool: simplemente fijan el valor y graban, sin rechazar si ya
        //      coincide) — así que si 'apply_plan' vuelve a ejecutar esta MISMA acción más tarde (su
        //      propia re-validación de seguridad), no falla ni duplica nada.
        // NO se extiende a objetos NUEVOS (create_object) ni a add_variable (NO es idempotente —
        // "la variable ya existe" es un error real, ver AddVariableTool) ni a add_transaction_level/
        // add_sdt_item/add_sdt_variable sobre un objeto existente (no hay tool de reversión disponible
        // hoy) — esos casos siguen el mecanismo de simulación con temporales de siempre (Pasada 1/2 más
        // abajo), sin commit real anticipado, para no arriesgar el flujo de aprobación (nada nuevo debe
        // tocar la KB real antes de que el usuario apruebe el plan).
        private static readonly HashSet<string> RealDependencyTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "add_transaction_attribute", "update_object_property" };

        private static bool IsRealDependencyEligible(List<ToolCallEntry> groupList)
        {
            bool hasCreate = groupList.Any(a =>
                string.Equals(ToolNameNormalizer.Normalize(a.Tool), "create_object", StringComparison.OrdinalIgnoreCase));
            if (hasCreate) return false; // objeto nuevo: sigue el flujo normal de aprobación

            return groupList.All(a => RealDependencyTools.Contains(ToolNameNormalizer.Normalize(a.Tool)));
        }

        // Todo lo que hay que deshacer si, DESPUÉS de comprometer esta dependencia real, otro grupo del
        // MISMO plan falla su validación — el plan completo no es válido, así que nada de lo que este
        // método comprometió de más puede quedar en la KB real.
        private sealed class RealDependencyCommit
        {
            public string ObjName;
            public string ObjType;
            public List<string> CreatedAttrNames = new List<string>(); // atributos GLOBALES nuevos (attributeCreated=true) — no los preexistentes
            // Propiedades que este commit cambió sobre un objeto YA EXISTENTE (update_object_property) —
            // valor ANTERIOR guardado para poder restaurarlo si hay que revertir (a diferencia de un
            // atributo nuevo, aquí no hay "borrar" — el objeto ya existía, hay que devolverlo a como estaba).
            public List<(string PropertyName, string PreviousValue)> ChangedProperties = new List<(string, string)>();
        }

        private void RollbackRealDependencyCommits(List<RealDependencyCommit> commits, SessionContext session)
        {
            // Orden inverso: si D dependía de C (ambos comprometidos reales en este mismo run), deshacer
            // D antes que C reduce (no elimina del todo, GeneXus no lo exige) el riesgo de "no se puede
            // borrar, todavía está en uso".
            for (int i = commits.Count - 1; i >= 0; i--)
            {
                var c = commits[i];
                foreach (var attrName in c.CreatedAttrNames)
                {
                    try
                    {
                        // Bug real, reproducido 2026-07-19: borrar el Attribute global directo (sin sacarlo
                        // antes de la estructura de la Transaction, ver AddTransactionAttributeTool →
                        // level.AddAttribute) falla siempre con "Object(s) could not be deleted" — sigue
                        // "en uso" mientras 'c.ObjName' lo referencia en su estructura. remove_transaction_
                        // attribute lo saca de la estructura Y borra el global en un solo paso.
                        var del = _tools.Invoke("remove_transaction_attribute", new Dictionary<string, object>
                        {
                            { "objectName", c.ObjName },
                            { "objectType", c.ObjType },
                            { "attributeName", attrName },
                            { "deleteGlobal", true }
                        }, session);
                        if (del != null && del.Success)
                            Log.Warn($"[DryRun] Rollback dependencia real: atributo '{attrName}' de '{c.ObjName}' revertido (el plan completo no validó).");
                        else
                            Log.Warn($"[DryRun] Rollback dependencia real: no se pudo revertir atributo '{attrName}' de '{c.ObjName}': {del?.Error}");
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"[DryRun] Rollback dependencia real: excepción revirtiendo atributo '{attrName}' de '{c.ObjName}': {ex.Message}");
                    }
                }

                foreach (var (propName, prevValue) in c.ChangedProperties)
                {
                    try
                    {
                        var upd = _tools.Invoke("update_object_property", new Dictionary<string, object>
                        {
                            { "objectName", c.ObjName },
                            { "objectType", c.ObjType },
                            { "propertyName", propName },
                            { "propertyValue", prevValue ?? string.Empty }
                        }, session);
                        if (upd != null && upd.Success)
                            Log.Warn($"[DryRun] Rollback dependencia real: propiedad '{propName}' de '{c.ObjName}' restaurada a '{prevValue}' (el plan completo no validó).");
                        else
                            Log.Warn($"[DryRun] Rollback dependencia real: no se pudo restaurar propiedad '{propName}' de '{c.ObjName}': {upd?.Error}");
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"[DryRun] Rollback dependencia real: excepción restaurando propiedad '{propName}' de '{c.ObjName}': {ex.Message}");
                    }
                }
            }
        }

        // Valida en un temporal AISLADO (solo estas acciones, sin mapas de renombre cruzados — no hacen
        // falta: por IsRealDependencyEligible sabemos que esto es SOLO add_transaction_attribute y/o
        // update_object_property sobre un objeto que YA EXISTE) y, si pasa, aplica las MISMAS acciones
        // contra el objeto REAL (nombre real, sin prefijo). Devuelve null si comprometió bien (con
        // 'commit' poblado para poder revertir después si otro grupo del plan falla) o el mensaje de
        // error si no pasó la validación (nada se toca en la KB real en ese caso).
        private string TryValidateAndCommitRealDependency(string objName, string objType,
            List<ToolCallEntry> groupList, SessionContext session, CancellationToken cancellationToken,
            out RealDependencyCommit commit)
        {
            commit = null;
            var tempName = TempObjectName(objName, objType);

            System.Threading.Monitor.Enter(GetTempLock(tempName));
            try
            {
                CleanupResidualTemp(tempName, objType, session);

                var createPars = new Dictionary<string, object>
                {
                    { "objectName", tempName },
                    { "objectType", objType },
                    { "description", $"{objType} para {objName}" }
                };
                var cr = _tools.Invoke("create_object", createPars, session);
                if (!cr.Success && cr.Error != null
                    && cr.Error.IndexOf("already exists", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    CleanupResidualTemp(tempName, objType, session);
                    cr = _tools.Invoke("create_object", createPars, session);
                }
                if (!cr.Success)
                    return SanitizeTempName(cr.Error, tempName, objName);

                // Siempre es una modificación (IsRealDependencyEligible exige que NO haya create_object
                // en este grupo) — sembrar el temporal con el estado real actual antes de aplicar el
                // atributo nuevo, para validar contra el objeto completo, no contra uno vacío.
                SeedTemporaryWithExistingState(tempName, objType, objName, session);

                foreach (var a in groupList)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var tool = ToolNameNormalizer.Normalize(a.Tool);
                    var pars = RemapName(a.Parameters, objName, tempName);
                    if (string.Equals(tool, "add_transaction_attribute", StringComparison.OrdinalIgnoreCase)
                        && pars.TryGetValue("dataType", out var dt) && dt != null && !string.IsNullOrWhiteSpace(dt.ToString())
                        && pars.TryGetValue("attributeName", out var an) && an != null && !string.IsNullOrWhiteSpace(an.ToString()))
                    {
                        pars["attributeName"] = TempAttrName(an.ToString());
                    }
                    var r = _tools.Invoke(tool, pars, session);
                    if (!r.Success)
                    {
                        LogTempSetPartFailure(tool, pars, tempName, objName, r.Error);
                        var filteredDepError = FilterUncopiedVariableErrors(tempName, objName, tool, pars, r.Error);
                        if (filteredDepError != null)
                            return SanitizeTempName(filteredDepError, tempName, objName);
                    }
                }

                // Validó OK en el temporal — limpiarlo YA (no hace falta que sobreviva: la dependencia va
                // a existir REAL en un instante) y comprometer las mismas acciones contra el objeto real.
                CleanupResidualTemp(tempName, objType, session);

                var result = new RealDependencyCommit { ObjName = objName, ObjType = objType };
                foreach (var a in groupList)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var tool = ToolNameNormalizer.Normalize(a.Tool);

                    // update_object_property: guardar el valor ANTERIOR (objeto YA EXISTENTE, real)
                    // ANTES de cambiarlo — es lo único que permite restaurarlo si otro grupo del plan
                    // falla después (ver RollbackRealDependencyCommits).
                    if (string.Equals(tool, "update_object_property", StringComparison.OrdinalIgnoreCase)
                        && a.Parameters.TryGetValue("propertyName", out var propNameObj) && propNameObj != null)
                    {
                        var propName = propNameObj.ToString();
                        string previousValue = null;
                        try
                        {
                            var propsResult = _tools.Invoke("get_object_properties",
                                new Dictionary<string, object> { { "objectName", objName }, { "objectType", objType } }, session);
                            if (propsResult?.Success == true && propsResult.Data != null)
                            {
                                var allProps = JObject.FromObject(propsResult.Data)["allProperties"] as JArray;
                                var match = allProps?.FirstOrDefault(p =>
                                    string.Equals(p["name"]?.ToString(), propName, StringComparison.OrdinalIgnoreCase));
                                previousValue = match?["value"]?.ToString();
                            }
                        }
                        catch (Exception ex) { Log.Warn($"[DryRun] No se pudo leer el valor anterior de '{propName}' en '{objName}' antes de comprometer: {ex.Message}"); }
                        result.ChangedProperties.Add((propName, previousValue));
                    }

                    var r = _tools.Invoke(tool, a.Parameters, session);
                    if (!r.Success)
                    {
                        // No debería pasar (ya validó en el temporal) pero si el SDK real falla igual
                        // (ej. condición de carrera con otra sesión), deshacer lo que este mismo grupo ya
                        // comprometió antes de fallar, y no dejar nada a medias.
                        RollbackRealDependencyCommits(new List<RealDependencyCommit> { result }, session);
                        return $"Validó en temporal pero falló al comprometer real: {r.Error}";
                    }
                    if (r.Data != null && string.Equals(tool, "add_transaction_attribute", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            var jo = r.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(r.Data));
                            if (jo.Value<bool?>("attributeCreated") == true)
                            {
                                var createdAttrName = jo.Value<string>("attributeName");
                                if (!string.IsNullOrWhiteSpace(createdAttrName))
                                    result.CreatedAttrNames.Add(createdAttrName);
                            }
                        }
                        catch (Exception ex) { Log.Warn($"[DryRun] No se pudo leer attributeCreated (commit real) de '{objName}': {ex.Message}"); }
                    }
                }

                Log.Info($"[DryRun] Dependencia real comprometida: '{objType}:{objName}' ({groupList.Count} acción(es)).");
                commit = result;
                return null;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                return SanitizeTempName(ex.Message, tempName, objName);
            }
            finally
            {
                System.Threading.Monitor.Exit(GetTempLock(tempName));
            }
        }

        public DryRunResult ValidateStrong(SessionContext session, IEnumerable<ToolCallEntry> actions,
            DryRunResult previousResult = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            // Botón "Detener": DryRun corre 100% sincrónico contra el SDK real de GeneXus (crear
            // temporal, clonar, Save, leer Messages) — sin este chequeo, un plan de varios objetos
            // seguía validando el resto aunque el usuario ya hubiera pedido cancelar, porque nada
            // dentro del loop miraba el token. Se chequea al entrar y entre cada objeto del grupo.
            cancellationToken.ThrowIfCancellationRequested();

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

            // ═══════════════════════════════════════════════════════════════════════════════════════
            // DEPENDENCIAS REALES — grupos elegibles (ver IsRealDependencyEligible) se validan en su
            // propio temporal y, si pasan, se COMPROMETEN REALES de inmediato (create/Save contra la
            // KB real, con su nombre real) — antes de tocar el resto del plan. Así, cuando le toque el
            // turno a un objeto NUEVO del mismo plan que referencia esta dependencia (Pasada 1/2 más
            // abajo), la referencia ya existe de VERDAD con su nombre real — no hace falta simularla ni
            // renombrarla. Si CUALQUIER otro grupo del plan falla más adelante, todo lo comprometido aquí
            // se revierte (ver RollbackRealDependencyCommits) — el plan es todo o nada.
            // ═══════════════════════════════════════════════════════════════════════════════════════
            var simulatedGroupNames = new List<string>();
            var realDependencyCommits = new List<RealDependencyCommit>();
            bool realDependencyFailed = false;

            foreach (var objName in groupActions.Keys)
            {
                var groupList = groupActions[objName];
                if (!IsRealDependencyEligible(groupList))
                {
                    simulatedGroupNames.Add(objName);
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();

                if (realDependencyFailed)
                {
                    // Un grupo anterior de este mismo bloque ya falló — no tiene sentido comprometer más
                    // dependencias reales de un plan que de todos modos no va a validar completo.
                    simulatedGroupNames.Add(objName);
                    continue;
                }

                var objType = groupTypes[objName] ?? ResolveExistingObjectType(objName, session);
                if (string.IsNullOrWhiteSpace(objType))
                {
                    // No se pudo resolver el tipo real — no se puede comprometer como dependencia real
                    // con confianza; cae al mecanismo de simulación de siempre para este grupo.
                    simulatedGroupNames.Add(objName);
                    continue;
                }

                var error = TryValidateAndCommitRealDependency(objName, objType, groupList, session,
                    cancellationToken, out var commit);
                if (error != null)
                {
                    result.Errores.Add($"{objType}:{objName}: {SanitizeTempName(error, TempObjectName(objName, objType), objName)}");
                    result.GroupActionsHash[objName] = ComputeGroupHash(groupList);
                    result.GroupErrors[objName] = new List<string> { result.Errores[result.Errores.Count - 1] };
                    realDependencyFailed = true;
                    continue;
                }

                realDependencyCommits.Add(commit);
                result.GroupActionsHash[objName] = ComputeGroupHash(groupList);
                result.GroupErrors[objName] = new List<string>();
            }

            if (realDependencyFailed)
            {
                RollbackRealDependencyCommits(realDependencyCommits, session);
                result.Executable = false;
                Log.Info($"[DryRun fuerte] ejecutable={result.Executable}, errores={result.Errores.Count}.");
                return result;
            }

            // Mapa global nombre-real→nombre-temporal SOLO para los grupos SIMULADOS (objetos nuevos, o
            // existentes con cambios que no se pueden comprometer reales de antemano — ver
            // IsRealDependencyEligible). Las dependencias reales de arriba NO entran aquí a propósito: ya
            // existen de verdad con su nombre real, así que una referencia a ellas desde el código de un
            // grupo simulado debe quedar TAL CUAL está (sería un bug renombrarla a un temporal que ya no
            // hace falta). Bug real, reproducido 2026-07-19 (AsignacionViaje/ApruebaViaje): un Procedure
            // NUEVO que referencia un atributo agregado a una Transaction YA EXISTENTE (solo se modifica,
            // no se crea) en el MISMO plan fallaba siempre en el DryRun — la Transaction modificada
            // quedaba con su nombre REAL en el código del Procedure nuevo, que no tiene ese atributo (el
            // atributo nuevo solo existía en la copia temporal AISLADA de la Transaction, ya borrada para
            // cuando le tocaba el turno al Procedure). Ahora ese caso ya no necesita mapa: la Transaction
            // se comprometió real arriba.
            var objectRenameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var gObjName in simulatedGroupNames)
            {
                groupTypes.TryGetValue(gObjName, out var gType);
                objectRenameMap[gObjName] = TempObjectName(gObjName, gType);
            }
            WarnOnDuplicateTempNames(objectRenameMap, "objetos");

            // Mapa global nombre-real→nombre-temporal de los atributos que ALGÚN grupo SIMULADO de este
            // plan va a crear — antes era local a cada grupo (attrRenameMap dentro del loop), así que
            // una referencia desde OTRO objeto del mismo plan nunca se enteraba de este renombre (mismo
            // bug de fondo que el de objectRenameMap arriba, pero a nivel atributo). Se arma ANTES de
            // procesar cualquier grupo, escaneando las acciones de los grupos SIMULADOS únicamente.
            var globalAttrRenameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var gObjName in simulatedGroupNames)
            {
                foreach (var a in groupActions[gObjName])
                {
                    if (!string.Equals(ToolNameNormalizer.Normalize(a.Tool), "add_transaction_attribute", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var dt = GetParam(a, "dataType");
                    var an = GetParam(a, "attributeName");
                    if (!string.IsNullOrWhiteSpace(dt) && !string.IsNullOrWhiteSpace(an))
                        globalAttrRenameMap[an] = TempAttrName(an);
                }
            }
            WarnOnDuplicateTempNames(globalAttrRenameMap, "atributos");

            var groupStates = new Dictionary<string, GroupDryRunState>(StringComparer.OrdinalIgnoreCase);

            // ═══════════════════════════════════════════════════════════════════════════════════════
            // PASADA 1 — crear (o sembrar, si es modificación) los objetos SIMULADOS del plan (ver
            // arriba: las dependencias reales elegibles ya se comprometieron real y quedaron afuera de
            // esta lista) y aplicarles SOLO su metadata (variables/atributos/niveles). Ningún temporal se
            // borra todavía: queda vivo para la Pasada 2, así una referencia cruzada de OTRO objeto
            // SIMULADO del mismo plan encuentra el cambio pendiente ya "grabado" (Save() real, aunque con
            // nombre temporal) en vez de nada. Para referencias a una dependencia real (arriba) no hace
            // falta nada de esto: ya existe de verdad con su nombre real.
            // ═══════════════════════════════════════════════════════════════════════════════════════
            foreach (var objName in simulatedGroupNames)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var objType     = groupTypes[objName];
                var groupList   = groupActions[objName];
                var actionsHash = ComputeGroupHash(groupList);
                var state = new GroupDryRunState { ActionsHash = actionsHash, ErrorsBeforeGroup = result.Errores.Count };
                groupStates[objName] = state;

                // Grupo IDÉNTICO (mismo objName, mismas acciones) a una corrida ANTERIOR pasada en
                // 'previousResult' — reusar su resultado sin tocar el SDK. Ver comentario en la firma
                // del método para el bug de performance real que esto resuelve.
                if (previousResult != null
                    && previousResult.GroupActionsHash.TryGetValue(objName, out var prevHash)
                    && string.Equals(prevHash, actionsHash, StringComparison.Ordinal))
                {
                    previousResult.GroupErrors.TryGetValue(objName, out var cachedErrors);
                    if (cachedErrors != null && cachedErrors.Count > 0)
                        result.Errores.AddRange(cachedErrors);
                    result.GroupActionsHash[objName] = actionsHash;
                    result.GroupErrors[objName] = cachedErrors ?? new List<string>();
                    Log.Debug($"[DryRun] Grupo '{objName}' sin cambios desde la corrida anterior — " +
                              $"sandbox no recreado, resultado reusado ({cachedErrors?.Count ?? 0} error(es)).");
                    state.SkipPassB = true;
                    continue;
                }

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
                        result.GroupActionsHash[objName] = actionsHash;
                        result.GroupErrors[objName] = result.Errores.Skip(state.ErrorsBeforeGroup).ToList();
                        state.SkipPassB = true;
                        continue;
                    }
                }
                state.ObjType = objType;

                // Mismo nombre que el mapa de renombre global (las referencias cruzadas ya apuntan a él);
                // el tipo recién resuelto solo se usa si el grupo no estaba en el mapa.
                var tempName = objectRenameMap.TryGetValue(objName, out var mappedTemp)
                    ? mappedTemp
                    : TempObjectName(objName, objType);
                state.TempName = tempName;
                state.IsModification = !groupList.Any(a =>
                    string.Equals(ToolNameNormalizer.Normalize(a.Tool), "create_object", StringComparison.OrdinalIgnoreCase));

                // Bug real, el MÁS repetido de todo el historial del proyecto (151 ocurrencias en 11 días
                // de log): dos ValidateStrong concurrentes sobre el MISMO objeto (ej. un reintento de
                // Sentinel disparado mientras el intento anterior todavía no terminó de limpiar su propio
                // temporal) colisionan sobre el mismo 'tempName' — uno crea, el otro lo encuentra "already
                // exists", o uno borra el temporal que el otro seguía usando a mitad de validación. Este
                // lock ahora se mantiene tomado desde AQUÍ (Pasada 1) hasta la limpieza final (después de
                // la Pasada 2) — Monitor.Enter/Exit manual en vez de 'lock(){}' porque el bloque ya no
                // puede cerrarse dentro de esta misma iteración: el temporal sigue vivo para la Pasada 2.
                System.Threading.Monitor.Enter(GetTempLock(tempName));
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
                        // Monitor.Exit NO se llama aquí — 'state.Created' queda false y la limpieza final
                        // (después de la Pasada 2) es la ÚNICA que libera este lock, para nunca liberarlo
                        // dos veces (ver 'foreach (var kv in groupStates)' al final del método).
                        result.Errores.Add($"Temporal {objType}:{objName}: {SanitizeTempName(cr.Error, tempName, objName)}");
                        result.GroupActionsHash[objName] = actionsHash;
                        result.GroupErrors[objName] = result.Errores.Skip(state.ErrorsBeforeGroup).ToList();
                        state.SkipPassB = true;
                        continue;
                    }
                    state.Created = true;

                    // Para planes de modificación: copiar el estado actual del objeto real al temporal
                    // antes de aplicar el plan, para que GeneXus valide contra el estado real completo.
                    if (state.IsModification)
                        SeedTemporaryWithExistingState(tempName, objType, objName, session);

                    var metadataActions = OrderActionsForValidation(groupList)
                        .Where(a => MetadataTools.Contains(ToolNameNormalizer.Normalize(a.Tool)))
                        .ToList();
                    foreach (var a in metadataActions)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var tool = ToolNameNormalizer.Normalize(a.Tool);
                        var pars = RemapName(a.Parameters, objName, tempName);
                        // Reescribe referencias a atributos ya renombrados por CUALQUIER grupo de este
                        // plan (mapa GLOBAL, ver arriba) dentro del código de ESTA acción, ANTES de
                        // aplicar el prefijo del atributo que esta misma acción pueda estar creando.
                        pars = RemapAttributeReferences(pars, globalAttrRenameMap);
                        // Reescribe referencias a OTROS objetos que este mismo plan también toca (mapa
                        // GLOBAL, ver arriba) — ej. New(OtraTransaccion) o Call(OtroProcedure,...).
                        pars = RemapObjectReferences(pars, objectRenameMap);
                        // Bug real, reproducido (Proveedor/ProveedorNombre/ProveedorRUC): los atributos que
                        // el plan crea de cero durante este DryRun quedaban con su nombre REAL (final) todo
                        // el rato que dura la validación — RemapName solo tocaba 'objectName', nunca
                        // 'attributeName'. Se prefija también el nombre del atributo con GxBTemp_, igual
                        // que el objeto — pero SOLO cuando 'dataType' viene presente (atributo nuevo); si
                        // no trae dataType, es una referencia a un atributo global YA EXISTENTE que hay
                        // que dejar tal cual.
                        if (string.Equals(tool, "add_transaction_attribute", StringComparison.OrdinalIgnoreCase)
                            && pars.TryGetValue("dataType", out var dt) && dt != null && !string.IsNullOrWhiteSpace(dt.ToString())
                            && pars.TryGetValue("attributeName", out var an) && an != null && !string.IsNullOrWhiteSpace(an.ToString()))
                        {
                            pars["attributeName"] = TempAttrName(an.ToString());
                        }
                        var r = _tools.Invoke(tool, pars, session);
                        if (!r.Success)
                        {
                            LogTempSetPartFailure(tool, pars, tempName, objName, r.Error);
                            var rawObjName = pars.TryGetValue("objectName", out var on) && on != null ? on.ToString() : "?";
                            Log.Warn($"[DryRun/ToolError] tool='{tool}' objectName='{rawObjName}' tempName='{tempName}' realName='{objName}' error CRUDO: {r.Error}");
                            var filteredError = FilterUncopiedVariableErrors(tempName, objName, tool, pars, r.Error);
                            if (filteredError == null) { continue; }   // todos los errores eran por variables no copiables
                            var errMsg = SanitizeTempName(filteredError, tempName, objName);
                            if (!IsDerivedFromPriorError(errMsg, result.Errores))
                                result.Errores.Add($"{objType}:{objName}: {errMsg}");
                            else
                                Log.Debug($"[DryRun] Error derivado (omitiendo) en '{objName}' accion {tool}: {errMsg}");
                            state.SkipPassB = true;
                            continue;
                        }
                        // Atributo global creado de verdad (no uno que ya existía) — anotarlo para
                        // borrarlo en la limpieza final. Solo si 'attributeCreated'=true: uno preexistente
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
                                        state.CreatedAttrNames.Add(createdAttrName);
                                }
                            }
                            catch (Exception ex) { Log.Warn($"[DryRun] No se pudo leer attributeCreated de add_transaction_attribute: {ex.Message}"); }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // Botón "Detener" — no es un error de validación, debe propagarse tal cual para que
                    // el llamador (Sentinel/ValidateAndCorrect) lo distinga de un fallo real. La limpieza
                    // final (después de este método) recorre igual todos los estados creados hasta aquí.
                    throw;
                }
                catch (Exception ex)
                {
                    result.Errores.Add($"DryRun '{objName}': {SanitizeTempName(ex.Message, tempName, objName)}");
                    state.SkipPassB = true;
                }
            }

            // ═══════════════════════════════════════════════════════════════════════════════════════
            // PASADA 2 — recién ahora se aplica el CÓDIGO (SourcePart/EventsPart/RulesPart, add_rule,
            // add_event) de cada objeto SIMULADO. Todos sus temporales de la Pasada 1 siguen vivos, así
            // que cualquier referencia cruzada a un atributo/objeto de OTRO grupo SIMULADO del mismo plan
            // ya existe grabada (aunque sea con nombre temporal) — nunca "en la nada". Una referencia a
            // una dependencia real (comprometida arriba, antes de la Pasada 1) tampoco necesita nada de
            // esto: ya existe de verdad.
            // ═══════════════════════════════════════════════════════════════════════════════════════
            foreach (var objName in simulatedGroupNames)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!groupStates.TryGetValue(objName, out var state) || state.SkipPassB) continue;

                var groupList = groupActions[objName];
                var tempName  = state.TempName;
                var objType   = state.ObjType;

                try
                {
                    var codeActions = OrderActionsForValidation(groupList)
                        .Where(a =>
                        {
                            var tool = ToolNameNormalizer.Normalize(a.Tool);
                            if (string.Equals(tool, "create_object", StringComparison.OrdinalIgnoreCase)) return false;   // ya se creó en Pasada 1
                            if (string.Equals(tool, "restore_object", StringComparison.OrdinalIgnoreCase)) return false;  // ver comentario histórico abajo
                            return !MetadataTools.Contains(tool); // ya se aplicó en Pasada 1
                        })
                        .ToList();

                    foreach (var a in codeActions)
                    {
                        // Botón "Detener": cada iteración es una llamada DISCRETA al SDK (un solo
                        // Invoke ya terminado), nunca a mitad de un Save().
                        cancellationToken.ThrowIfCancellationRequested();
                        var tool = ToolNameNormalizer.Normalize(a.Tool);
                        var pars = RemapName(a.Parameters, objName, tempName);
                        pars = RemapAttributeReferences(pars, globalAttrRenameMap);
                        pars = RemapObjectReferences(pars, objectRenameMap);
                        // Remapea attributeName con prefijo GxBTmp_ para remove_transaction_attribute,
                        // igual que ya se hace para add en Pasada 1. Sin esto, el DryRun busca el
                        // nombre sin prefijo en el temporal, no lo encuentra, y da falso positivo.
                        if (string.Equals(tool, "remove_transaction_attribute", StringComparison.OrdinalIgnoreCase)
                            && pars.TryGetValue("attributeName", out var remAn) && remAn != null && !string.IsNullOrWhiteSpace(remAn.ToString()))
                        {
                            pars["attributeName"] = TempAttrName(remAn.ToString());
                        }
                        var r = _tools.Invoke(tool, pars, session);
                        if (!r.Success)
                        {
                            LogTempSetPartFailure(tool, pars, tempName, objName, r.Error);
                            var filteredError = FilterUncopiedVariableErrors(tempName, objName, tool, pars, r.Error);
                            if (filteredError == null) { continue; }   // todos los errores eran por variables no copiables
                            var errMsg = SanitizeTempName(filteredError, tempName, objName);
                            if (!IsDerivedFromPriorError(errMsg, result.Errores))
                                result.Errores.Add($"{objType}:{objName}: {errMsg}");
                            else
                                Log.Debug($"[DryRun] Error derivado (omitiendo) en '{objName}' accion {tool}: {errMsg}");
                            continue;
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    result.Errores.Add($"DryRun '{objName}': {SanitizeTempName(ex.Message, tempName, objName)}");
                }
                finally
                {
                    result.GroupActionsHash[objName] = state.ActionsHash;
                    result.GroupErrors[objName] = result.Errores.Skip(state.ErrorsBeforeGroup).ToList();
                }
            }

            // ═══════════════════════════════════════════════════════════════════════════════════════
            // LIMPIEZA FINAL — borra TODOS los temporales creados en la Pasada 1 (y sus atributos
            // globales), ahora que ya no hace falta que sigan vivos, y libera los locks tomados arriba.
            // restore_object (ver Pasada 2): NO se simula — se salteó en ambas pasadas y se ejecuta
            // directo al aplicar el plan real, porque tiene efecto permanente (importa un XPZ real).
            //
            // Bug real, reproducido (2026-07-19, TotalPesoViaje/ValidarCapacidadCamion — el segundo
            // llama al primero): al mantener TODOS los temporales vivos hasta el final (a propósito, ver
            // Pasada 1/2 más arriba), borrarlos en orden arbitrario (el de 'groupStates', sin relación
            // con quién referencia a quién) intenta borrar 'GxBTmp_TotalPesoViaje' MIENTRAS
            // 'GxBTmp_ValidarCapacidadCamion' (que lo llama) todavía existe — GeneXus rechaza el borrado
            // con "Object(s) could not be deleted", dejando el temporal huérfano hasta la próxima
            // limpieza proactiva. No se calcula el orden real de dependencia (requeriría parsear
            // código, frágil) — en cambio, se reintenta en varias pasadas: cada vuelta borra lo que
            // pueda, y los que fallan por depender de otro que YA se borró en esta misma vuelta se
            // resuelven solos en la vuelta siguiente. Con N objetos, N vueltas alcanzan siempre
            // (peor caso: una cadena lineal completa de dependencias).
            // ═══════════════════════════════════════════════════════════════════════════════════════
            var pendingCleanup = new List<GroupDryRunState>();
            foreach (var kv in groupStates)
            {
                var state = kv.Value;
                if (state.TempName == null) continue; // nunca tomó lock (cache-reuse/nivel barato)
                if (!state.Created)
                {
                    // Lock tomado pero create_object falló o una excepción saltó antes de completarlo —
                    // única liberación de este lock (ver rama '!cr.Success' de la Pasada 1).
                    System.Threading.Monitor.Exit(GetTempLock(state.TempName));
                    continue;
                }
                pendingCleanup.Add(state);
            }

            int maxAttempts = pendingCleanup.Count;
            for (int attempt = 0; attempt < maxAttempts && pendingCleanup.Count > 0; attempt++)
            {
                var stillPending = new List<GroupDryRunState>();
                foreach (var state in pendingCleanup)
                {
                    var tempName = state.TempName;
                    var objType  = state.ObjType;
                    var delResult = _tools.Invoke("delete_object", new Dictionary<string, object>
                    {
                        { "objectName", tempName },
                        { "objectType", objType },
                        { "confirm", true },
                        { "skipRecycleBin", true }
                    }, session);
                    bool deleted = delResult != null && delResult.Success;
                    if (deleted) _uncopiedVarsByTemp.TryRemove(tempName, out _);
                    if (deleted)
                    {
                        var check = _tools.Invoke("check_object_exists", new Dictionary<string, object>
                        {
                            { "objectName", tempName },
                            { "objectType", objType }
                        }, session);
                        if (check?.Success == true && check.Data != null)
                        {
                            try
                            {
                                var jo = check.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(check.Data));
                                if (jo.Value<bool?>("exists") == true)
                                {
                                    deleted = false;
                                    Log.Warn($"[DryRun] delete_object reportó éxito pero check_object_exists confirma que '{tempName}' ({objType}) sigue existiendo — el SDK no persistió el borrado.");
                                }
                            }
                            catch { /* best-effort verification */ }
                        }
                    }
                    if (!deleted)
                    {
                        // Puede fallar porque OTRO temporal de este mismo plan todavía lo referencia
                        // (se resuelve solo en una vuelta siguiente) o por cualquier otra razón — no se
                        // distingue el motivo, simplemente se reintenta hasta 'maxAttempts' vueltas.
                        stillPending.Add(state);
                        continue;
                    }

                    // Transaction/BC auto-generan su atributo llave "{tempName}Id" al crearse (ver
                    // CreateObjectTool — se intentó sacar este auto-atributo pero GeneXus rechaza el
                    // Save() de una Transaction sin ningún atributo, así que se mantiene). delete_object
                    // del objeto NO lo borra en cascada (queda huérfano en el diccionario de la KB).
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
                    // DryRun (nombre real, no temporal). Sin esto quedaban huérfanos en la KB y
                    // colisionaban con la aplicación real del mismo plan.
                    foreach (var createdAttrName in state.CreatedAttrNames)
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

                    System.Threading.Monitor.Exit(GetTempLock(tempName));
                }
                pendingCleanup = stillPending;
            }

            // Si después de N vueltas (N = cantidad de objetos) todavía queda algo sin borrar, no es un
            // problema de orden — es un fallo real (ej. el objeto quedó bloqueado por otra causa). Se
            // loguea y se libera el lock igual: la próxima corrida lo encuentra y lo limpia proactivamente
            // (CleanupResidualTemp, arriba), así que dejarlo sin liberar el lock sería peor (bloquearía
            // toda validación futura de ese mismo objeto).
            foreach (var stuck in pendingCleanup)
            {
                Log.Warn($"[DryRun] No se pudo borrar temporal '{stuck.TempName}' tras {maxAttempts} reintento(s) — queda residual, se limpiará en la próxima corrida.");
                System.Threading.Monitor.Exit(GetTempLock(stuck.TempName));
            }

            // Acciones sin objectName (huérfanas) → nivel barato
            if (orphans.Count > 0)
            {
                var cheap = Validate(session, orphans);
                foreach (var err in cheap.Errores) result.Errores.Add(err);
            }

            result.Executable = result.Errores.Count == 0;

            // Si algún grupo SIMULADO (objeto nuevo, o modificación no elegible) falló, el plan completo
            // no es válido — deshacer las dependencias reales comprometidas más arriba (ver
            // RealDependencyCommit): un plan que no valida entero no debe dejar NADA real a medias.
            if (!result.Executable && realDependencyCommits.Count > 0)
                RollbackRealDependencyCommits(realDependencyCommits, session);

            // Plan válido con dependencias reales comprometidas: informar al llamador QUÉ se comprometió
            // (ver DryRunResult.RealDependencyCommits) para que pueda revertirlo si el usuario más tarde
            // RECHAZA la tarjeta del plan — aquí adentro no hay forma de saberlo, esta corrida ya terminó.
            if (result.Executable)
                foreach (var c in realDependencyCommits)
                    result.RealDependencyCommits[c.ObjName] = new List<string>(c.CreatedAttrNames);

            Log.Info($"[DryRun fuerte] ejecutable={result.Executable}, errores={result.Errores.Count}.");
            return result;
        }

        // Huella determinística de las acciones de un grupo (mismo objectName), para detectar entre
        // ciclos de Sentinel si ese grupo cambió o no — ver 'previousResult' en ValidateStrong. Solo
        // sirve para comparar contra una huella calculada de la MISMA forma (aquí mismo) en otra
        // corrida; no es un hash criptográfico ni estable entre versiones.
        private static string ComputeGroupHash(List<ToolCallEntry> groupList) =>
            JsonConvert.SerializeObject(groupList, Formatting.None);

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
            // Nombre temporal truncado+hash (objetos de nombre largo): el simple recorte del prefijo
            // dejaría el nombre truncado, que no es el real → primero se reemplaza por el nombre real.
            if (!string.IsNullOrEmpty(tempName) && !string.IsNullOrEmpty(realName)
                && !string.Equals(tempName, TempPrefix + realName, StringComparison.OrdinalIgnoreCase))
                text = System.Text.RegularExpressions.Regex.Replace(
                    text, System.Text.RegularExpressions.Regex.Escape(tempName), realName.Replace("$", "$$"),
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return TempPrefixPattern.Replace(text, string.Empty);
        }



        private static string GetParam(ToolCallEntry a, string key)
        {
            if (a == null || a.Parameters == null) return null;
            return a.Parameters.TryGetValue(key, out var v) ? v?.ToString() : null;
        }

        // Detecta si un error es derivado de uno ya registrado (ej. "objeto no encontrado" después
        // de que la creación falló). Evita que el Sentinel reciba errores en cascada que no son
        // independientes y gaste ciclos corrigiendo síntomas en vez de causas.
        private static bool IsDerivedFromPriorError(string newError, List<string> priorErrors)
        {
            if (string.IsNullOrWhiteSpace(newError) || priorErrors == null || priorErrors.Count == 0)
                return false;
            foreach (var prev in priorErrors)
            {
                if (string.IsNullOrWhiteSpace(prev)) continue;
                if (newError.IndexOf("no encontrado", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    prev.IndexOf("no encontrado", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                if (newError.IndexOf("no existe", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    prev.IndexOf("no existe", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }
}
