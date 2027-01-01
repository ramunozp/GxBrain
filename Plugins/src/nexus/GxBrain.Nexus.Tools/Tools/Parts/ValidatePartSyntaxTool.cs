using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Services;
using Artech.Common.Diagnostics;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using Artech.Genexus.Common.Types;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>
    /// Valida código GeneXus candidato con el parser interno del IDE
    /// (EventsPart.ValidateData → ILanguageService.CreateEngine + ExecParseValidation).
    /// Soporta validación contra el ESTADO FUTURO del plan: las variables que el plan
    /// va a crear (pendingVariables) se aplican en memoria. Si hay variables pendientes,
    /// llama obj.Save() para que el parser GeneXus resuelva tipos SDT desde disco, y
    /// restaura el estado original (Source + variables) con un segundo Save() al finalizar.
    /// </summary>
    public class ValidatePartSyntaxTool : KbToolBase
    {
        public override string Name => "validate_part_syntax";

        public override string Description =>
            "Valida sintaxis de código GeneXus contra el parser interno del IDE. " +
            "Según el partName (EventsPart, RulesPart, SourcePart), valida contra la Part correspondiente. " +
            "Acepta variables pendientes para validar contra el estado futuro. No modifica la KB.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto usado como contexto"),
            Optional("objectType", "string",
                "Tipo del objeto. Si se omite, se auto-detecta.",
                null, KbObjectPartRegistry.AllTypes as List<string>),
            Required("code", "string", "Código GeneXus candidato a validar"),
            Optional("partName", "string",
                "Part a validar: EventsPart, RulesPart, SourcePart. Default: EventsPart.",
                "EventsPart"),
            Optional("pendingVariables", "string",
                "JSON array de variables que el plan creará antes de este código. " +
                "Cada item: {variableName, sdtName?, isCollection?, sdtModule?, dataType?, length?}. " +
                "Se aplican en memoria solo durante la validación.", null)
        );

        public override string RequiredPart => null;  // se valida dinámicamente según partName
        public override IReadOnlyList<string> ApplicableTypes => null;  // todos los tipos, validación dinámica

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name        = GetString(parameters, "objectName");
            string type        = GetString(parameters, "objectType");
            string code        = GetString(parameters, "code");
            string partName    = GetString(parameters, "partName") ?? GxPart.Events;
            string pendingJson = GetString(parameters, "pendingVariables");

            if (string.IsNullOrWhiteSpace(code))
                return ToolResult.Fail("El parámetro 'code' no puede estar vacío.");

            // Validar que el tipo de objeto tenga la Part solicitada (usando KbObjectPartRegistry)
            if (!string.IsNullOrWhiteSpace(type))
            {
                var partError = KbObjectPartRegistry.ValidatePartForType(type, partName);
                if (partError != null) return ToolResult.Fail(partError);
            }

            Log.Info($"[Sesión {session.SessionId}] validate_part_syntax sobre '{name}' tipo='{type}' part='{partName}' ({code.Length} chars).");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = GetLiveKbObject(model, name, type);
                if (obj == null)
                    return ToolResult.Fail($"Objeto '{name}' no encontrado en la KB.");

                if (string.Equals(partName, GxPart.Events, StringComparison.OrdinalIgnoreCase))
                    return ValidateEventsPart(obj, name, code, pendingJson, session);
                if (string.Equals(partName, GxPart.Rules, StringComparison.OrdinalIgnoreCase))
                    return ValidateRulesPart(obj, name, code, pendingJson, session);
                if (string.Equals(partName, GxPart.Source, StringComparison.OrdinalIgnoreCase))
                    return ValidateSourcePart(obj, name, code, pendingJson, session);

                return ToolResult.Fail($"validate_part_syntax: Part '{partName}' no soportada. Use EventsPart, RulesPart o SourcePart.");
            }
            catch (Exception ex)
            {
                Log.Error($"Error en validate_part_syntax de '{type}:{name}' part='{partName}'.", ex);
                throw;
            }
        }

        /// <summary>
        /// Aplica en memoria (sin Save) las variables que el plan creará, para que el parser
        /// valide contra el estado futuro. Retorna cuántas se aplicaron.
        /// Si hay variables pendientes, llama obj.Save() antes de ValidateData() y de nuevo
        /// después de removerlas, para que el parser GeneXus resuelva los tipos SDT desde disco.
        /// </summary>
        private int ApplyPendingVariables(KBModel model, VariablesPart vp, string pendingJson,
            List<Variable> addedVariables, SessionContext session)
        {
            if (string.IsNullOrWhiteSpace(pendingJson) || vp == null)
                return 0;

            JArray specs;
            try
            {
                specs = JArray.Parse(pendingJson);
            }
            catch (Exception ex)
            {
                Log.Warn($"[Sesión {session.SessionId}] validate_part_syntax: pendingVariables no es JSON array válido, se ignora: {ex.Message}");
                return 0;
            }

            int applied = 0;
            foreach (var token in specs.OfType<JObject>())
            {
                try
                {
                    string varName = token.Value<string>("variableName") ?? token.Value<string>("name");
                    if (string.IsNullOrWhiteSpace(varName))
                        continue;

                    bool exists = vp.Variables.Any(v =>
                        string.Equals(v.Name, varName, StringComparison.OrdinalIgnoreCase));
                    if (exists)
                        continue;

                    var variable = BuildPendingVariable(model, vp, varName, token);
                    vp.Variables.Add(variable);
                    addedVariables.Add(variable);
                    applied++;
                }
                catch (Exception ex)
                {
                    Log.Warn($"[Sesión {session.SessionId}] validate_part_syntax: no se pudo aplicar variable pendiente: {ex.Message}");
                }
            }

            return applied;
        }

        private ToolResult ValidateEventsPart(KBObject obj, string name, string code, string pendingJson, SessionContext session)
        {
            var eventsPart = obj.Parts.Get<EventsPart>();
            return eventsPart == null
                ? ToolResult.Fail($"El objeto '{name}' no tiene EventsPart.")
                : ValidateWithParser(obj, name, eventsPart, GxPart.Events, code, pendingJson, session);
        }

        private ToolResult ValidateRulesPart(KBObject obj, string name, string code, string pendingJson, SessionContext session)
        {
            var rulesPart = obj.Parts.Get<RulesPart>();
            return rulesPart == null
                ? ToolResult.Fail($"El objeto '{name}' no tiene RulesPart.")
                : ValidateWithParser(obj, name, rulesPart, GxPart.Rules, code, pendingJson, session);
        }

        private ToolResult ValidateSourcePart(KBObject obj, string name, string code, string pendingJson, SessionContext session)
        {
            var eventsPart = obj.Parts.Get<EventsPart>();
            if (eventsPart != null)
                return ValidateWithParser(obj, name, eventsPart, GxPart.Events, code, pendingJson, session);

            SourcePart source = obj is DataProvider dp
                ? (SourcePart)dp.DataProviderSource
                : obj.Parts.Get<ProcedurePart>();
            return source == null
                ? ToolResult.Fail($"NO VALIDADO: '{name}' no expone un Source que el parser de GeneXus pueda validar.")
                : ValidateWithParser(obj, name, source, GxPart.Source, code, pendingJson, session);
        }

        // Corre el parser real de GeneXus (ValidateData de la Part) con el código candidato y las
        // variables pendientes del plan, y deja la Part como estaba.
        private ToolResult ValidateWithParser(KBObject obj, string name, SourcePart part, string partLabel,
            string code, string pendingJson, SessionContext session)
        {
            var vp = obj.Parts.Get<VariablesPart>();
            var model = GetCurrentModel();

            string originalSource = part.Source;
            bool isValid = false;
            bool sourceRestored = false;
            int pendingApplied = 0;
            var messages = new OutputMessages();
            var addedVariables = new List<Variable>();
            bool savedForValidation = false;
            // Con cambios sin guardar en el editor, un Save() grabaría el trabajo del usuario.
            bool userHasUnsavedChanges = HasUnsavedEditorChanges(obj);
            try
            {
                pendingApplied = ApplyPendingVariables(model, vp, pendingJson, addedVariables, session);
                savedForValidation = addedVariables.Count > 0 && !userHasUnsavedChanges;
                if (savedForValidation)
                    obj.Save();
                part.Source = code;
                isValid = part.ValidateData(messages);
            }
            finally
            {
                try
                {
                    part.Source = originalSource;
                    sourceRestored = string.Equals(part.Source, originalSource, StringComparison.Ordinal);
                }
                catch (Exception rex)
                {
                    Log.Error($"validate_part_syntax: error restaurando Source original de '{name}'.", rex);
                }

                bool allRemovesSucceeded = true;
                foreach (var added in addedVariables)
                {
                    try { vp?.Variables.Remove(added); }
                    catch (Exception rex)
                    {
                        allRemovesSucceeded = false;
                        Log.Error($"validate_part_syntax: error removiendo variable temporal '&{added.Name}' de '{name}'.", rex);
                    }
                }

                if (savedForValidation)
                {
                    if (allRemovesSucceeded)
                    {
                        try { obj.Save(); }
                        catch (Exception rex) { Log.Error($"validate_part_syntax: error en Save de restauración de '{name}'.", rex); }
                    }
                    else
                    {
                        Log.Warn($"validate_part_syntax: Save de restauración omitido en '{name}'.");
                    }
                }
            }

            var errors = messages.OnlyErrors
                .Select(m => new { text = m.Text, level = m.Level.ToString(), type = m.GetType().Name }).ToList();
            var warnings = messages.OnlyWarnings
                .Select(m => new { text = m.Text, level = m.Level.ToString(), type = m.GetType().Name }).ToList();
            string note = userHasUnsavedChanges && addedVariables.Count > 0
                ? "El objeto tiene cambios sin guardar en el editor: no se guardó para validar, los errores " +
                  "sobre variables pendientes de tipo SDT pueden ser falsos."
                : null;

            Log.Info($"[validate_part_syntax({partLabel})] '{name}': isValid={isValid} " +
                     $"hasErrors={messages.HasErrors} errores={errors.Count} warnings={warnings.Count} " +
                     $"pendingApplied={pendingApplied} sourceRestored={sourceRestored}.");

            return ToolResult.Ok(new
            {
                objectName = name, isValid, hasErrors = messages.HasErrors,
                errors, warnings, errorText = messages.ErrorText, fullText = messages.FullText,
                pendingApplied, sourceRestored, note
            });
        }

        private bool HasUnsavedEditorChanges(KBObject obj)
        {
            try
            {
                return UIServices.DocumentManager != null
                    && UIServices.DocumentManager.IsOpenDocument(obj, out var doc)
                    && doc != null && doc.Dirty;
            }
            catch (Exception ex)
            {
                Log.Warn($"validate_part_syntax: no se pudo consultar el editor de '{obj.Name}', no se guardará: {ex.Message}");
                return true;
            }
        }

        private Variable BuildPendingVariable(KBModel model, VariablesPart vp,
            string varName, JObject spec)
        {
            var variable = new Variable(vp) { Name = varName };

            string sdtName = spec.Value<string>("sdtName");
            if (!string.IsNullOrWhiteSpace(sdtName))
            {
                LinkSdtType(model, variable, sdtName,
                    spec.Value<bool?>("isCollection") ?? false,
                    spec.Value<string>("sdtModule"));
                return variable;
            }

            string dataType = spec.Value<string>("dataType") ?? "VARCHAR";
            variable.Type = Enum.TryParse<eDBType>(dataType, true, out var parsedType)
                ? parsedType
                : eDBType.VARCHAR;
            int? length = spec.Value<int?>("length");
            if (length.HasValue && length.Value > 0)
                variable.Length = length.Value;
            return variable;
        }

        /// <summary>
        /// Enlaza el tipo SDT de una variable usando la MISMA lógica que AddSdtVariableTool
        /// (DataType.ParseInto con el string calificado "Nombre, Modulo"). Sin esto el parser
        /// no resuelve la estructura del SDT y reporta '.Id/.Type/.Description invalid property'
        /// y '.Add unknown function' como falsos errores durante el dry-run.
        /// </summary>
        private void LinkSdtType(KBModel model, Variable variable, string sdtName,
            bool isCollection, string sdtModule)
        {
            string parentName = sdtName.Contains('.') ? sdtName.Split('.')[0] : sdtName;
            var sdtObj = SDT.GetAll(model)
                .FirstOrDefault(s => string.Equals(s.Name, parentName, StringComparison.OrdinalIgnoreCase));

            // Built-in (Messages / Messages.Message) o tipo con módulo explícito:
            // enlazar con el string calificado completo "Nombre, Modulo" vía ParseInto.
            // NO enlazar "Messages.Message" al padre "Messages" (lo tiparía como colección
            // y rompería el acceso a .Id/.Type/.Description).
            bool isBuiltIn = IsKnownBuiltIn(sdtName);
            if (isBuiltIn || (sdtObj == null && !string.IsNullOrWhiteSpace(sdtModule)))
            {
                string module = !string.IsNullOrWhiteSpace(sdtModule) ? sdtModule : "GeneXus.Common";
                variable.IsCollection = isCollection;
                if (!DataType.ParseInto(model, $"{sdtName}, {module}", variable))
                    Log.Warn($"validate_part_syntax: no se pudo enlazar tipo built-in/externo '{sdtName}, {module}' para '&{variable.Name}'.");
            }
            else if (sdtObj != null)
            {
                variable.IsCollection = isCollection;
                variable.Type         = eDBType.GX_SDT;
                string resolvedTypeText = sdtName.Contains('.') ? sdtName : sdtObj.Name;
                if (!DataType.ParseInto(model, resolvedTypeText, variable))
                    Log.Warn($"validate_part_syntax: no se pudo enlazar SDT '{resolvedTypeText}' para '&{variable.Name}'.");
            }
            else
            {
                variable.IsCollection = isCollection;
                if (!DataType.ParseInto(model, sdtName, variable))
                    Log.Warn($"validate_part_syntax: tipo '{sdtName}' no resuelto para '&{variable.Name}' (sin módulo).");
            }
        }

        // Tipos built-in/externos de GeneXus que no son objetos SDT de la KB y se
        // resuelven por módulo (ej: Messages / Messages.Message en GeneXus.Common).
        private static bool IsKnownBuiltIn(string sdtName)
        {
            if (string.IsNullOrWhiteSpace(sdtName)) return false;
            string root = sdtName.Split('.')[0];
            return string.Equals(root, "Messages", StringComparison.OrdinalIgnoreCase);
        }
    }
}
