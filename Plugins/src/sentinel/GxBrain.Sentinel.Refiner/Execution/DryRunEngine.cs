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
        private readonly CountingToolsWrapper _countingTools;
        private readonly HashSet<string> _knownToolNames;

        // Un lock por nombre de temporal — serializa validaciones concurrentes sobre el MISMO objeto
        // (ver comentario en ValidateStrong). ConcurrentDictionary en vez de un lock global: validar
        // 'GxBTemp_Factura' no debe esperar a que termine una validación de 'GxBTemp_ViajeDespacho'.
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> _tempLocks =
            new System.Collections.Concurrent.ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        private object GetTempLock(string tempName) => _tempLocks.GetOrAdd(tempName, _ => new object());

        public DryRunEngine(IGxToolsWrapper tools)
        {
            _countingTools = new CountingToolsWrapper(tools ?? throw new ArgumentNullException(nameof(tools)));
            _tools = _countingTools;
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
        { "add_variable", "add_transaction_attribute", "add_transaction_level", "add_sdt_item",
          // Otro objeto del plan usa el nivel como tipo ('Sdt.Item') o llama al método: deben existir antes.
          "add_sdt_level", "add_external_method", "add_sdt_variable" };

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
            public string RootKey;      // clave real de una Transaction modificada
            public string RenamedTo;    // nombre del temporal después de rename_object
            public string CurrentName => RenamedTo ?? TempName;
            public bool SkipPassB;      // ya resuelto en Pasada 1 (cache/barato/creación fallida) — no tocar en Pasada 2 ni limpiar temporal
            public string ActionsHash;
            public int ErrorsBeforeGroup;
            public List<string> PassOneErrors = new List<string>(); // solo los de este grupo
            public HashSet<string> TempColors = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // add_theme_color
            public List<ToolCallEntry> Deferred;          // metadata que espera un SubType Group temporal
            public List<ToolCallEntry> DeferredOriginals; // las mismas acciones con sus nombres reales
        }

        /// <summary>Otro motor de validación; null = este plan se valida con temporales.</summary>
        public Func<SessionContext, IList<ToolCallEntry>, CancellationToken, DryRunResult> AlternativeValidator { get; set; }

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
            var perf     = new PassTimer(_countingTools);

            var missing = MissingParameters(list);
            if (missing.Count > 0)
            {
                result.Errores.AddRange(missing);
                result.Executable = false;
                Log.Info($"[DryRun fuerte] ejecutable=False, faltan parámetros en {missing.Count} acción(es).");
                return result;
            }

            var alternative = AlternativeValidator?.Invoke(session, list, cancellationToken);
            if (alternative != null) return alternative;

            // SubType Groups del plan cuyos subtipos usa otra acción: se crean como temporales antes de sus
            // consumidores (ver DryRunEngine.SubtypeTemps.cs). null = el plan no los necesita.
            var subtypes = BuildSubtypeTempPlan(list);
            // Un resultado reusado no recrea temporales, y un grupo puede necesitar el supertipo de otro objeto.
            if (subtypes != null) previousResult = null;
            result.Errores.AddRange(SubtypeErrors(list, subtypes, session));

            // Agrupar actions por objectName. Sin objectName → huérfanas.
            var groupActions = new Dictionary<string, List<ToolCallEntry>>();
            var groupTypes   = new Dictionary<string, string>();
            var orphans      = new List<ToolCallEntry>();

            var objectNames = GroupNames(list);
            for (int i = 0; i < list.Count; i++)
            {
                var a = list[i];
                var objName = objectNames[i];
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

            // Grupos que solo borran: sin temporal (ver DryRunEngine.DeleteGroups.cs).
            ValidateDeleteOnlyGroups(groupActions, groupTypes, result, session);
            // Grupos cuyo objeto es un atributo: se validan sin temporal (ver DryRunEngine.AttributeGroups.cs).
            var plannedAttributes = ValidateAttributeGroups(list, groupActions, groupTypes, result, session);
            // Grupos cuyo objeto es un SubType Group sin create_object (ver DryRunEngine.SubtypeGroups.cs).
            ValidateSubtypeGroupGroups(list, groupActions, groupTypes, result, session);

            perf.Lap("special-groups");

            // Validar nunca escribe con nombre real: todo grupo que queda se simula con temporales.
            var simulatedGroupNames = groupActions.Keys.ToList();

            // Objetos modificados que otro objeto del plan usa como tipo (ver DryRunEngine.ModifiedTypes.cs).
            var modified = FindModifiedTypes(simulatedGroupNames, groupActions, groupTypes, session);

            // Los grupos aislados del resto se validan en memoria (ver DryRunEngine.InMemory.cs).
            // Con subtipos o claves compartidas, antes se graban como temporales solo atributos y grupos
            // (ver DryRunEngine.SharedTemps.cs).
            var memory = RunInMemoryPhase(simulatedGroupNames, groupActions, groupTypes, list, subtypes,
                result, previousResult, session, cancellationToken, modified);
            simulatedGroupNames = memory.Remaining;
            memory.Rebuild.UnionWith(ProvidersOf(plannedAttributes, simulatedGroupNames, groupActions));
            subtypes = memory.Subtypes;
            perf.Lap("in-memory");

            // Mapa global nombre-real→nombre-temporal de los objetos del plan: las referencias entre ellos
            // apuntan a los temporales.
            var objectRenameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var gObjName in simulatedGroupNames)
            {
                groupTypes.TryGetValue(gObjName, out var gType);
                objectRenameMap[gObjName] = TempObjectName(gObjName, gType);
            }
            AddRenameTemps(simulatedGroupNames, groupActions, groupTypes, objectRenameMap);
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
            // La clave "{Nombre}Id" de cada Transaction/BC NUEVA simulada: en el sandbox existe como
            // "{temporal}Id" (GeneXus la crea con el temporal). Otra transacción del mismo plan que la usa
            // como referencia (sin dataType) debe apuntar a ese nombre; si no, "Atributo global no encontrado".
            foreach (var gObjName in simulatedGroupNames)
            {
                var create = groupActions[gObjName].FirstOrDefault(a => ActionTarget.AutoKeyAttributeName(a) != null);
                var key = ActionTarget.AutoKeyAttributeName(create);
                if (key != null && objectRenameMap.TryGetValue(gObjName, out var tempObj) && !globalAttrRenameMap.ContainsKey(key))
                    globalAttrRenameMap[key] = tempObj + "Id";
            }
            AddLevelKeyTemps(simulatedGroupNames.SelectMany(n => groupActions[n]), globalAttrRenameMap, session);
            PrepareSubtypeTemps(subtypes, simulatedGroupNames.SelectMany(n => groupActions[n]), globalAttrRenameMap);
            WarnOnDuplicateTempNames(globalAttrRenameMap, "atributos");

            var planTypes = PlanTypes(list);
            var planObjectModules = PlanObjectModules(list);
            foreach (var p in modified.Providers)
                planTypes[p.Key] = new PlanType { Kind = p.Value.Kind, Existing = true };
            simulatedGroupNames = OrderByTypeProviders(simulatedGroupNames, groupActions, planTypes,
                previousResult, memory.Rebuild, modified);
            // Un renombrado reusado no dejaría el temporal con el nombre nuevo.
            memory.Rebuild.UnionWith(simulatedGroupNames.Where(n => groupActions[n].Any(IsRename)));

            var groupStates = new Dictionary<string, GroupDryRunState>(StringComparer.OrdinalIgnoreCase);
            var plannedIndexes = new PlannedIndexChanges();

            // La limpieza corre en el 'finally': también ante "Detener" (la cancelación se relanza después
            // de limpiar) o cualquier excepción. Ver DryRunEngine.TempCleanup.cs.
            // restore_object (ver Pasada 2): NO se simula — se salteó en ambas pasadas y se ejecuta
            // directo al aplicar el plan real, porque tiene efecto permanente (importa un XPZ real).
            var batchScope = simulatedGroupNames.Count > 0 ? OpenBatchScope(session) : null;
            try
            {
                // ═══════════════════════════════════════════════════════════════════════════════════════
                // PASADA 1 — crear (o sembrar, si es modificación) los objetos SIMULADOS del plan y aplicarles SOLO su metadata (variables/atributos/niveles). Ningún temporal se
                // borra todavía: queda vivo para la Pasada 2, así una referencia cruzada de OTRO objeto
                // SIMULADO del mismo plan encuentra el cambio pendiente ya "grabado" (Save() real, aunque con
                // nombre temporal) en vez de nada.
                // ═══════════════════════════════════════════════════════════════════════════════════════
                foreach (var objName in simulatedGroupNames)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var objType     = groupTypes[objName];
                    var groupList   = groupActions[objName];
                    var actionsHash = ComputeGroupHash(groupList);
                    // Los grupos de subtipos que ya tienen sus supertipos se crean antes del próximo objeto.
                    CreateReadySubtypeGroups(subtypes, false, result, globalAttrRenameMap, session, cancellationToken);
                    var state = new GroupDryRunState { ActionsHash = actionsHash, ErrorsBeforeGroup = result.Errores.Count };
                    groupStates[objName] = state;

                    // Grupo IDÉNTICO (mismo objName, mismas acciones) a una corrida ANTERIOR pasada en
                    // 'previousResult' — reusar su resultado sin tocar el SDK. Ver comentario en la firma
                    // del método para el bug de performance real que esto resuelve.
                    // Un proveedor que otro grupo necesita como temporal no puede reusar su resultado.
                    if (previousResult != null && !memory.Rebuild.Contains(objName)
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
                    state.TempName = tempName; // desde aquí CleanupSandbox libera el lock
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
                        CopyDomainParams(createAction, createPars);
                        // Un Domain modificado: su temporal nace con el tipo y los valores del real.
                        if (state.IsModification && string.Equals(objType, "Domain", StringComparison.OrdinalIgnoreCase))
                            CopyExistingDomain(objName, createPars, session);

                        var metadataActions = OrderActionsForValidation(groupList)
                            .Where(a => MetadataTools.Contains(ToolNameNormalizer.Normalize(a.Tool)))
                            .ToList();
                        // Al final: la propiedad se activa con la estructura ya armada.
                        metadataActions.AddRange(groupList.Where(a => IsNewBusinessComponent(a, groupList)));
                        // Los parámetros se preparan antes de crear: una Transaction nueva se arma junto con sus
                        // atributos en un solo guardado (ver TransactionBatch).
                        var prepared = new List<ToolCallEntry>
                            { new ToolCallEntry { Tool = "create_object", Parameters = createPars } };
                        foreach (var a in metadataActions)
                        {
                            var tool = ToolNameNormalizer.Normalize(a.Tool);
                            var pars = RemapName(a.Parameters, objName, tempName);
                            // Reescribe referencias a atributos ya renombrados por CUALQUIER grupo de este
                            // plan (mapa GLOBAL, ver arriba) dentro del código de ESTA acción, ANTES de
                            // aplicar el prefijo del atributo que esta misma acción pueda estar creando.
                            pars = RemapAttributeReferences(pars, globalAttrRenameMap);
                            // Reescribe referencias a OTROS objetos que este mismo plan también toca (mapa
                            // GLOBAL, ver arriba) — ej. New(OtraTransaccion) o Call(OtroProcedure,...).
                            pars = RemapObjectReferences(pars, objectRenameMap, planObjectModules);
                            RemapTypeReferences(a.Parameters, pars, planTypes, objectRenameMap);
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
                            // Referencia (sin dataType) a un atributo que OTRO grupo simulado de este plan crea
                            // (su clave automática o un atributo con tipo): en el sandbox existe con su nombre
                            // temporal, no con el real.
                            else if (string.Equals(tool, "add_transaction_attribute", StringComparison.OrdinalIgnoreCase)
                                && pars.TryGetValue("attributeName", out var refAn) && refAn != null
                                && globalAttrRenameMap.TryGetValue(refAn.ToString(), out var refTemp))
                            {
                                pars["attributeName"] = refTemp;
                            }
                            prepared.Add(new ToolCallEntry { Tool = tool, Parameters = pars });
                        }

                        // Bug real, reproducido (Factura, 2026-07-15): un residuo de un ciclo anterior (el
                        // objeto temporal se borró bien, pero su atributo clave AUTO-GENERADO no) deja un
                        // atributo GLOBAL huérfano (ej. 'GxBTemp_FacturaId') que bloquea CUALQUIER intento
                        // futuro de crear el mismo temporal — GeneXus rechaza el auto-atributo clave por
                        // colisión de nombre. El reintento reactivo de abajo solo borraba el OBJETO, nunca
                        // el atributo, así que fallaba IDÉNTICO ciclo tras ciclo (Sentinel agotaba los 5 sin
                        // ninguna chance real). Limpieza proactiva ANTES de intentar crear: arrancar de un
                        // estado limpio en vez de reaccionar recién después del error.
                        CleanupResidualTemp(tempName, objType, session);
                        int leading = state.IsModification ? 1 : TransactionBatch.Length(prepared, 0);
                        var created = leading > 1 ? TryBatch(prepared, 0, leading, session) : null;
                        int noBatchUntil = 0;
                        int first = 1;
                        if (created != null)
                        {
                            state.Created = true;
                            state.CreatedAttrNames.AddRange(CreatedAttributes(created));
                            first = leading;
                        }
                        else
                        {
                            noBatchUntil = leading;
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
                                // El lock NO se libera aquí: lo libera CleanupSandbox (una sola vez).
                                result.Errores.Add($"Temporal {objType}:{objName}: {SanitizeTempName(cr.Error, tempName, objName)}");
                                result.GroupActionsHash[objName] = actionsHash;
                                result.GroupErrors[objName] = result.Errores.Skip(state.ErrorsBeforeGroup).ToList();
                                state.SkipPassB = true;
                                continue;
                            }
                            state.Created = true;
                        }

                        // Para planes de modificación: copiar el estado actual del objeto real al temporal
                        // antes de aplicar el plan, para que GeneXus valide contra el estado real completo.
                        if (state.IsModification)
                        {
                            modified.Providers.TryGetValue(objName, out var asType);
                            state.RootKey = SeedTemporaryWithExistingState(tempName, objType, objName, session,
                                VariableTypeMap(modified, objName, objectRenameMap));
                            if (asType?.SdtItems != null) SeedSdtItems(tempName, asType.SdtItems, session);
                        }

                        // Lo que usa un subtipo cuyo grupo todavía no existe en el sandbox queda para después
                        // (ver DryRunEngine.SubtypeTemps.cs).
                        var originals = new List<ToolCallEntry> { createAction };
                        originals.AddRange(metadataActions);
                        DeferSubtypeActions(subtypes, state, originals, prepared, first);
                        ApplyMetadataActions(prepared, first, noBatchUntil, state, objName, result, session, cancellationToken);
                        MarkProvidedAttributes(subtypes, originals.Take(prepared.Count));
                        // Antes de que otro objeto lo enlace como tipo.
                        if (modified.Providers.TryGetValue(objName, out var provider))
                            ActivateBusinessComponent(provider, tempName, session);
                    }
                    catch (OperationCanceledException)
                    {
                        // Botón "Detener" — no es un error de validación, debe propagarse tal cual para que
                        // el llamador (Sentinel/ValidateAndCorrect) lo distinga de un fallo real. La limpieza
                        // final (el finally que envuelve las pasadas) recorre igual todos los estados creados hasta aquí.
                        throw;
                    }
                    catch (Exception ex)
                    {
                        result.Errores.Add($"DryRun '{objName}': {SanitizeTempName(ex.Message, tempName, objName)}");
                        state.SkipPassB = true;
                    }
                }

                // Los errores de la Pasada 1 de cada grupo van desde su marca hasta la del siguiente.
                var passOne = simulatedGroupNames.Where(groupStates.ContainsKey).Select(n => groupStates[n]).ToList();
                for (int s = 0; s < passOne.Count; s++)
                {
                    int end = s + 1 < passOne.Count ? passOne[s + 1].ErrorsBeforeGroup : result.Errores.Count;
                    passOne[s].PassOneErrors = result.Errores.Skip(passOne[s].ErrorsBeforeGroup)
                        .Take(end - passOne[s].ErrorsBeforeGroup).ToList();
                }

                CompleteSubtypeTemps(subtypes, simulatedGroupNames, groupActions, groupStates, result,
                    globalAttrRenameMap, session, cancellationToken);

                perf.Lap("pass1-metadata");

                // ═══════════════════════════════════════════════════════════════════════════════════════
                // PASADA 2 — recién ahora se aplica el CÓDIGO (SourcePart/EventsPart/RulesPart, add_rule,
                // add_event) de cada objeto SIMULADO. Todos sus temporales de la Pasada 1 siguen vivos, así
                // que cualquier referencia cruzada a un atributo/objeto de OTRO grupo SIMULADO del mismo plan
                // ya existe grabada (aunque sea con nombre temporal) — nunca "en la nada".
                // ═══════════════════════════════════════════════════════════════════════════════════════
                // Los dominios primero; después los cambios sobre atributos, que pueden asignarlos, y por
                // último el código, que ya ve los atributos como van a quedar.
                Func<string, bool> isDomain = n => groupStates.TryGetValue(n, out var s)
                    && string.Equals(s.ObjType, "Domain", StringComparison.OrdinalIgnoreCase);
                // Luego los renombrados (otro objeto puede usar ya el nombre nuevo) y quienes cambian su 'parm'.
                var codeOrder = simulatedGroupNames
                    .OrderBy(n => isDomain(n) ? 0 : groupActions[n].Any(IsRename) ? 1
                        : ChangesParm(groupActions[n], groupTypes[n]) ? 2 : 3).ToList();
                int domains = codeOrder.Count(isDomain);
                for (int g = 0; g <= codeOrder.Count; g++)
                {
                    if (g == domains)
                        ValidatePlannedAttributes(plannedAttributes, globalAttrRenameMap, objectRenameMap,
                            result, session, cancellationToken);
                    if (g == codeOrder.Count) break;
                    var objName = codeOrder[g];
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!groupStates.TryGetValue(objName, out var state) || state.SkipPassB) continue;
                    var errorsBefore = result.Errores.Count;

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
                                return !MetadataTools.Contains(tool) && !IsNewBusinessComponent(a, groupList); // Pasada 1
                            })
                            .ToList();

                        foreach (var a in codeActions)
                        {
                            // Botón "Detener": cada iteración es una llamada DISCRETA al SDK (un solo
                            // Invoke ya terminado), nunca a mitad de un Save().
                            cancellationToken.ThrowIfCancellationRequested();
                            var tool = ToolNameNormalizer.Normalize(a.Tool);
                            var pars = RemapName(a.Parameters, objName, tempName);
                            // Acción del propio objeto (con el nombre viejo o el nuevo): va a su nombre actual.
                            if (a.Parameters.ContainsKey("objectName")) pars["objectName"] = state.CurrentName;
                            pars = RemapAttributeReferences(pars, globalAttrRenameMap);
                            pars = RemapObjectReferences(pars, objectRenameMap, planObjectModules);
                            RemapModifiedKeys(pars, modified, objName, objectRenameMap);
                            RemapOwnKey(pars, state.RootKey, tempName);
                            RemapHunks(pars, !state.IsModification, globalAttrRenameMap, objectRenameMap, planObjectModules);
                            RemapThemeColor(tool, pars, state);
                            if (IsRename(a) && !PrepareRename(a, pars, objName, state, list, result, session)) continue;
                            // Solo un atributo que crea el plan existe en el temporal con nombre GxBTmp_; uno
                            // preexistente se siembra con su nombre real (prefijarlo daba un falso "no estaba").
                            if (string.Equals(tool, "remove_transaction_attribute", StringComparison.OrdinalIgnoreCase)
                                && pars.TryGetValue("attributeName", out var remAn) && remAn != null
                                && globalAttrRenameMap.TryGetValue(remAn.ToString(), out var remTemp))
                            {
                                pars["attributeName"] = remTemp;
                            }
                            // Un atributo que no es del plan se saca del temporal, pero su global nunca se borra.
                            else if (string.Equals(tool, "remove_transaction_attribute", StringComparison.OrdinalIgnoreCase)
                                && pars.ContainsKey("deleteGlobal"))
                                pars["deleteGlobal"] = false;
                            // Índices: solo se validan, nunca se ejecutan (ver DryRunEngine.Indexes.cs).
                            if (string.Equals(tool, "table_manage_index", StringComparison.OrdinalIgnoreCase))
                            {
                                pars = BuildIndexValidationParams(a, pars, state.IsModification, plannedIndexes, out var indexError);
                                if (indexError != null) result.Errores.Add($"{objType}:{objName}: {indexError}");
                                if (pars == null) continue;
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
                        // Solo los errores de este grupo: entre las dos pasadas se agregan los de otros.
                        result.GroupErrors[objName] = state.PassOneErrors.Concat(result.Errores.Skip(errorsBefore)).ToList();
                    }
                }
            }
            finally
            {
                perf.Lap("pass2-code");
                try { CleanupSandbox(groupStates, globalAttrRenameMap.Values, subtypes, session); }
                finally { CloseBatchScope(batchScope); }
                perf.Lap("cleanup");
            }

            // Las de los grupos ya creados como temporales no se repiten en el nivel barato.
            orphans.RemoveAll(memory.Handled.Contains);
            if (subtypes != null) orphans.RemoveAll(subtypes.Handles);

            // Acciones sin objectName (huérfanas) → nivel barato
            if (orphans.Count > 0)
            {
                var cheap = Validate(session, orphans);
                foreach (var err in cheap.Errores) result.Errores.Add(err);
            }

            result.Executable = result.Errores.Count == 0;

            perf.Lap("orphans");
            perf.Total();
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

            DeleteTempPalette(tempName, objType, session);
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

        // Quitan algo que el código viejo del objeto todavía puede usar.
        private static readonly HashSet<string> RemovalTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "remove_transaction_attribute", "remove_variable" };

        private static readonly HashSet<string> CodeTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "set_part_content", "add_rule", "add_event", "suggest_code_hunks" };

        // Reordena acciones para DryRun: primero todo lo que no es set_part_content (en orden
        // original), luego los set_part_content en orden SourcePart → EventsPart → RulesPart y, si el
        // plan trae código para el objeto, al final lo que quita atributos o variables.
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
            if (result.Any(a => CodeTools.Contains(ToolNameNormalizer.Normalize(a.Tool ?? ""))))
                result = result.OrderBy(a => RemovalTools.Contains(ToolNameNormalizer.Normalize(a.Tool ?? "")) ? 1 : 0).ToList();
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
