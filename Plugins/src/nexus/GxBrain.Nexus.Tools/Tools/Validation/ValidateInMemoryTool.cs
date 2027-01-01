using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Common.Diagnostics;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Transaction;
using GxTransaction = Artech.Genexus.Common.Objects.Transaction;

namespace GxBrain.Nexus.Tools.Tools.Validation
{
    /// <summary>
    /// TOOL INTERNA (oculta al LLM): arma el objeto de un grupo del plan en memoria y llama a
    /// KBObject.Validate (lo mismo que ejecuta Save antes de grabar). El objeto no se graba; solo los
    /// atributos nuevos de una Transaction, con nombre temporal, y se borran antes de responder.
    /// Ante cualquier cosa que no sepa reproducir responde "no-soportado" y el DryRun usa temporales.
    /// </summary>
    public class ValidateInMemoryTool : KbToolBase
    {
        public override string Name => DryRunSupport.ValidateInMemory;
        public override bool IsReadOnly => false;
        public override bool RequiresDiffApproval => false;

        public override string Description =>
            "INTERNA. Valida en memoria las acciones de un objeto del plan.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Objeto del grupo"),
            Required("objectType", "string", "Tipo del objeto"),
            Required("actions", "array", "Acciones del grupo, en orden de validación"),
            Optional("attributeTempNames", "object", "Nombre temporal de cada atributo que el grupo puede crear"),
            Optional("sharedAttributes", "object", "Atributos temporales ya grabados por el DryRun (nombre real → temporal)")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");
            var actions = parameters["actions"] as IList<ToolCallEntry>;
            var model = GetCurrentModel();
            if (actions == null || model == null)
                return Result(InMemoryValidationResult.Unsupported, "sin-kb-o-sin-acciones");

            parameters.TryGetValue("attributeTempNames", out var tempNames);
            var perf = new PerfSteps(Log, Name, $"{type}:{name}");
            parameters.TryGetValue("sharedAttributes", out var shared);
            var temporaries = new TemporaryAttributes(model, tempNames as IDictionary<string, string>,
                shared as IDictionary<string, string>);
            try
            {
                var builder = new InMemoryObjectBuilder(model, temporaries);
                var obj = builder.Build(name, type, actions);
                perf.Lap("build");
                if (obj == null)
                    return Result(InMemoryValidationResult.Unsupported, builder.Reason);

                var output = new OutputMessages();
                bool valid = obj.Validate(output);
                perf.Lap("Validate");
                if (valid)
                    return CheckIndexes(model, temporaries, obj, name, actions);

                var detail = temporaries.ToReal(output.ErrorText);
                if (string.IsNullOrWhiteSpace(detail))
                    return Result(InMemoryValidationResult.Unsupported, "rechazo-sin-detalle");
                // KBObject.Validate convierte sus propias excepciones en mensajes: no son errores del código.
                if (RejectionFormatter.LooksLikeException(detail))
                {
                    Log.Warn($"Validate de '{type}:{name}' en memoria lanzó: {detail}");
                    return Result(InMemoryValidationResult.Unsupported, "excepcion-en-validate");
                }
                return Result(InMemoryValidationResult.Rejected,
                    error: temporaries.ToReal(RejectionFormatter.Format(name, type, actions, output)));
            }
            catch (Exception ex)
            {
                Log.Warn($"No se pudo validar '{type}:{name}' en memoria: {temporaries.ToReal(ex.Message)}");
                return Result(InMemoryValidationResult.Unsupported, "excepcion:" + ex.GetType().Name);
            }
            finally
            {
                temporaries.DeleteSaved();
                perf.Lap("cleanup");
            }
        }

        // Con el objeto ya válido: los índices se comprueban por reglas contra la estructura en memoria.
        private ToolResult CheckIndexes(KBModel model, TemporaryAttributes temporaries, KBObject obj,
            string name, IList<ToolCallEntry> actions)
        {
            var indexes = actions.Where(a => ToolNameNormalizer.Normalize(a.Tool) == "table_manage_index").ToList();
            if (indexes.Count == 0 || !(obj is GxTransaction trn))
                return Result(InMemoryValidationResult.Valid);

            var columns = new List<ICollection<string>>();
            foreach (var level in trn.Structure.GetLevels())
            {
                var names = level.Attributes.Select(a => temporaries.ToReal(a.Attribute.Name)).ToList();
                for (var parent = level.Parent; parent != null; parent = parent.Parent)
                    names.AddRange(parent.Attributes.Where(a => a.IsKey)
                        .Select(a => temporaries.ToReal(a.Attribute.Name)));
                columns.Add(names);
            }

            var check = InMemoryIndexValidator.Check(indexes, columns,
                column => FindAttribute(model, temporaries.Current(column)) != null,
                index => TableIndexStore.OwnerOf(model, index)?.Name);
            if (check.Error != null)
                return Result(InMemoryValidationResult.Rejected,
                    error: $"table_manage_index en '{name}': {check.Error}", conclusive: true);
            return check.Unsupported != null
                ? Result(InMemoryValidationResult.Unsupported, check.Unsupported)
                : Result(InMemoryValidationResult.Valid);
        }

        private static ToolResult Result(string status, string reason = null, string error = null,
            bool conclusive = false)
            => ToolResult.Ok(new InMemoryValidationResult
            {
                Status = status, Reason = reason, Error = error, Conclusive = conclusive
            });
    }
}
