using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Sentinel.Execution
{
    public partial class DryRunEngine
    {
        // El temporal de un Domain tiene que crearse con el mismo tipo y valores que el real.
        private static void CopyDomainParams(ToolCallEntry create, Dictionary<string, object> target)
        {
            if (create?.Parameters == null) return;
            foreach (var key in new[] { "dataType", "length", "decimals", "signed", "enumValues" })
                if (create.Parameters.TryGetValue(key, out var value) && value != null)
                    target[key] = value;
        }

        private void CopyExistingDomain(string name, Dictionary<string, object> target, SessionContext session)
        {
            var real = ReadData("get_domain_values", name, "Domain", session);
            if (real == null) return;
            foreach (var key in new[] { "dataType", "length", "decimals", "signed" })
                if (real[key] is JValue value && value.Value != null) target[key] = value.Value;
            if (real["enumValues"] is JArray values && values.Count > 0) target["enumValues"] = values.ToString();
        }
    }
}
