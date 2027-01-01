using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Descriptors;
using Artech.Architecture.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;

namespace GxBrain.Nexus.Tools.Tools.Validation
{
    /// <summary>
    /// TOOL INTERNA: borra varios temporales (prefijo GxBTmp_) con una sola llamada a KBObject.Delete.
    /// Data = nombres que siguen existiendo o que no pudo tratar; el DryRun los reintenta uno por uno.
    /// </summary>
    public class DeleteTemporariesTool : KbToolBase
    {
        public override string Name => DryRunSupport.DeleteTemporaries;
        public override bool IsReadOnly => false;
        public override bool RequiresDiffApproval => false;
        public override string Description => "INTERNA. Borra objetos temporales de validación.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("items", "array", "Temporales a borrar (nombre y tipo)")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            var items = parameters["items"] as IList<TemporaryRef>;
            var model = GetCurrentModel();
            if (items == null || model == null)
                return ToolResult.Fail("Sin temporales o sin KB activa.");

            var skipped = items.Where(i => !TempObjectNameGuard.IsTempName(i.Name)
                || KBObjectDescriptor.Get(i.Type) == null).ToList();
            var targets = items.Except(skipped).ToList();
            var perf = new PerfSteps(Log, Name, targets.Count.ToString());
            var found = Find(model, targets);
            perf.Lap("find");
            try
            {
                if (found.Count > 0) KBObject.Delete(found);
                perf.Lap("Delete");
            }
            catch (Exception ex)
            {
                Log.Warn($"Borrado conjunto de temporales incompleto: {ex.Message}");
            }

            var left = found.Count > 0
                ? Find(model, targets).Select(o => o.Name).ToList()
                : new List<string>();
            perf.Lap("verify");
            left.AddRange(skipped.Select(i => i.Name));
            return ToolResult.Ok(left);
        }

        private static List<KBObject> Find(KBModel model, List<TemporaryRef> targets)
        {
            var types = targets.ToLookup(t => t.Name, t => KBObjectDescriptor.Get(t.Type).Id,
                StringComparer.OrdinalIgnoreCase);
            return model.Objects.GetAll()
                .Where(o => types[o.Name].Contains(o.Type))
                .ToList();
        }
    }
}
