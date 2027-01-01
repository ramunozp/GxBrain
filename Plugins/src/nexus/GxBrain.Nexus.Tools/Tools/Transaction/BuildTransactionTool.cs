using System;
using System.Collections.Generic;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common.Parts;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Crud;
using GxBrain.Nexus.Tools.Tools.Parts;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>
    /// TOOL INTERNA (oculta al LLM): ejecuta un lote de TransactionBatch (create_object de una Transaction,
    /// atributos, niveles y Business Component, seguidos de sus reglas y eventos) con un solo Save.
    /// Todo o nada: ante
    /// cualquier fallo borra lo que grabó y el llamador repite las acciones una por una.
    /// </summary>
    public class BuildTransactionTool : KbToolBase
    {
        private readonly CreateObjectTool _create = new CreateObjectTool();
        private readonly AddTransactionAttributeTool _add = new AddTransactionAttributeTool();
        private readonly AddTransactionLevelTool _level = new AddTransactionLevelTool();
        private readonly BatchBusinessComponent _businessComponent = new BatchBusinessComponent();
        private readonly AddRuleTool _rule = new AddRuleTool();
        private readonly AddEventTool _event = new AddEventTool();
        private readonly SetPartContentTool _setPart = new SetPartContentTool();

        public override string Name => InternalToolNames.BuildTransaction;
        public override bool IsReadOnly => false;
        public override bool RequiresDiffApproval => false;

        public override string Description =>
            "INTERNA. Crea o amplía una Transaction (atributos, reglas y eventos) con un solo guardado.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre de la Transaction"),
            Required("actions", "array", "Acciones del lote, en orden")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            var actions = parameters["actions"] as IList<ToolCallEntry>;
            if (actions == null || actions.Count == 0)
                return ToolResult.Fail("Lote sin acciones.");

            var model = GetCurrentModel();
            if (model == null)
                return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            var createdAttributes = new List<Artech.Genexus.Common.Objects.Attribute>();
            var undoInMemory = new List<Action>();
            var restoreGlobals = new List<Action>();
            var logMessages = new List<string>();
            var expected = new List<Func<Artech.Genexus.Common.Objects.Transaction, string>>();
            bool isNew = string.Equals(ToolNameNormalizer.Normalize(actions[0].Tool), "create_object",
                StringComparison.OrdinalIgnoreCase);
            bool saved = false;
            try
            {
                var results = new List<object>();
                var perf = new PerfSteps(Log, Name, name);
                Artech.Genexus.Common.Objects.Transaction trn;
                if (isNew)
                {
                    var head = (IReadOnlyDictionary<string, object>)actions[0].Parameters;
                    string desc = GetString(head, "description", string.Empty);
                    if (string.IsNullOrWhiteSpace(desc))
                        desc = $"Transaction para {name}";
                    var error = ValidateDescriptionLength(desc, $"Transaction '{name}'")
                                ?? CreateObjectTool.CheckNew(model, name, "Transaction", false);
                    if (error != null)
                        return ToolResult.Fail(error);
                    error = ContainerPlacement.Resolve(model, head, out var container);
                    if (error != null)
                        return ToolResult.Fail(error);
                    trn = _create.BuildTransaction(model, name, desc, false, out var key);
                    if (key != null) createdAttributes.Add(key);
                    ContainerPlacement.Assign(trn, container);
                    results.Add(CreateObjectTool.CreatedPayload(name, "Transaction", desc, false));
                }
                else
                {
                    trn = FindObject(model, name, "Transaction") as Artech.Genexus.Common.Objects.Transaction;
                    if (trn == null)
                        return ToolResult.Fail($"Transaction '{name}' no encontrada en la KB.");
                }
                perf.Lap("prepare");

                for (int i = isNew ? 1 : 0; i < actions.Count; i++)
                {
                    var pars = (IReadOnlyDictionary<string, object>)actions[i].Parameters;
                    var tool = ToolNameNormalizer.Normalize(actions[i].Tool);
                    bool isLevel = string.Equals(tool, "add_transaction_level", StringComparison.OrdinalIgnoreCase);
                    if (!isLevel && !string.Equals(tool, "add_transaction_attribute", StringComparison.OrdinalIgnoreCase))
                    {
                        var part = string.Equals(tool, "update_object_property", StringComparison.OrdinalIgnoreCase)
                            ? _businessComponent.Apply(trn, pars, expected)
                            : ApplyPart(tool, trn, pars);
                        if (part.Error != null)
                            return ToolResult.Fail($"{tool}: {part.Error}");
                        undoInMemory.Add(part.Undo);
                        results.Add(part.Payload);
                        continue;
                    }
                    var error = isLevel ? _level.CheckRequired(pars) : _add.CheckRequired(pars);
                    var change = error != null ? AttributeChange.Failed(error)
                        : isLevel ? _level.Apply(model, trn, pars) : _add.Apply(model, trn, pars);
                    var attrName = GetString(pars, isLevel ? "keyAttributeName" : "attributeName");
                    if (change.Error != null)
                        return ToolResult.Fail($"Atributo '{attrName}': {change.Error}");
                    expected.Add(isLevel
                        ? ExpectedLevel(GetString(pars, "levelName"), attrName)
                        : ExpectedAttribute(GetInt(pars, "levelIndex", 0), attrName));
                    undoInMemory.Add(change.RemoveFromLevel);
                    restoreGlobals.Add(change.RestoreGlobal);
                    logMessages.Add(change.LogMessage);
                    if (change.CreatedGlobal != null) createdAttributes.Add(change.CreatedGlobal);
                    results.Add(change.Payload);
                }
                perf.Lap("apply-changes");

                var rules = trn.Parts.Get<RulesPart>()?.Source;
                var events = trn.Parts.Get<EventsPart>()?.Source;
                trn.Save();
                saved = true;
                perf.Lap("trn.Save");

                var reread = (Artech.Genexus.Common.Objects.Transaction)Reread(model, trn);
                var diff = new ReadBackDiff()
                    .Note(ReadBackText.Missing("reglas", rules, reread.Parts.Get<RulesPart>()?.Source))
                    .Note(ReadBackText.Missing("eventos", events, reread.Parts.Get<EventsPart>()?.Source));
                foreach (var check in expected) diff.Note(check(reread));
                if (diff.Result != null)
                    return ReadBackFailed($"la Transaction '{name}'", diff.Result, () =>
                    {
                        // Primero la Transaction: mientras referencie los atributos nuevos no se pueden borrar.
                        if (isNew) trn.Delete();
                        else
                        {
                            UndoSequence.RunReversed(undoInMemory,
                                ex => Log.Warn($"No se pudo deshacer en memoria un cambio del lote: {ex.Message}"));
                            trn.Save();
                        }
                        Discard(new List<Action>(), restoreGlobals, createdAttributes, isNew);
                    });
                foreach (var message in logMessages) Log.Info(message);
                return ToolResult.Ok(new TransactionBatchResult { Results = results });
            }
            catch (Exception ex)
            {
                Log.Warn($"Falló el guardado conjunto de '{name}': {ex.Message}");
                return ToolResult.Fail(BuildSaveError($"guardar Transaction '{name}'", ex));
            }
            finally
            {
                if (!saved) Discard(undoInMemory, restoreGlobals, createdAttributes, isNew);
            }
        }

        // Lo que debe verse al releer la Transaction guardada: null = está.
        private static Func<Artech.Genexus.Common.Objects.Transaction, string> ExpectedAttribute(int levelIndex,
            string attrName) => saved =>
        {
            var levels = saved.Structure.GetLevels().ToList();
            return levelIndex < levels.Count && TransactionLevelAttributes.Find(levels[levelIndex], attrName) != null
                ? null
                : $"el atributo '{attrName}' no quedó en la estructura";
        };

        private static Func<Artech.Genexus.Common.Objects.Transaction, string> ExpectedLevel(string levelName,
            string keyName) => saved =>
        {
            var level = saved.Structure.GetLevels()
                .FirstOrDefault(l => string.Equals(l.Name, levelName, StringComparison.OrdinalIgnoreCase));
            if (level == null) return $"el nivel '{levelName}' no quedó en la estructura";
            return TransactionLevelAttributes.Find(level, keyName)?.IsKey == true
                ? null
                : $"'{keyName}' no quedó como clave del nivel '{levelName}'";
        };

        private PartChange ApplyPart(string tool, Artech.Genexus.Common.Objects.Transaction trn,
            IReadOnlyDictionary<string, object> pars)
        {
            string type = GetString(pars, "objectType");
            if (string.IsNullOrWhiteSpace(type)) type = "Transaction";
            switch (tool)
            {
                case "add_rule":
                    var ruleError = _rule.CheckRequired(pars);
                    return ruleError != null ? PartChange.Failed(ruleError) : _rule.Apply(trn, type, pars);
                case "add_event":
                    var eventError = _event.CheckRequired(pars);
                    return eventError != null ? PartChange.Failed(eventError) : _event.Apply(trn, type, pars);
                case "set_part_content":
                    var setError = _setPart.CheckRequired(pars);
                    return setError != null ? PartChange.Failed(setError) : _setPart.ApplyRulesOrEvents(trn, type, pars);
                default:
                    return PartChange.Failed("acción no admitida en el guardado conjunto.");
            }
        }

        // Deja la KB (y la Transaction en memoria, que el SDK puede tener en caché) como antes del lote.
        private void Discard(List<Action> undoInMemory, List<Action> restoreGlobals,
            List<Artech.Genexus.Common.Objects.Attribute> createdAttributes, bool isNew)
        {
            if (!isNew)
                UndoSequence.RunReversed(undoInMemory,
                    ex => Log.Warn($"No se pudo deshacer en memoria un cambio del lote: {ex.Message}"));

            // Los atributos globales que ya existían se restauran aunque la Transaction fuera nueva.
            UndoSequence.RunReversed(restoreGlobals,
                ex => Log.Warn($"No se pudo restaurar un atributo global modificado por el lote: {ex.Message}"));

            for (int i = createdAttributes.Count - 1; i >= 0; i--)
            {
                try { createdAttributes[i].Delete(); }
                catch (Exception ex) { Log.Warn($"No se pudo borrar el atributo '{createdAttributes[i].Name}': {ex.Message}"); }
            }
        }
    }
}
