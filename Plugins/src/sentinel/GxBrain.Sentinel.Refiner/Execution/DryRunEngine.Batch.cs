using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    // Guardado conjunto de una Transaction (ver TransactionBatch), igual que al aplicar el plan real.
    public partial class DryRunEngine
    {
        // null = no se pudo (no quedó nada escrito): el llamador ejecuta las acciones una por una, que es
        // lo que identifica cuál falla.
        private TransactionBatchResult TryBatch(IList<ToolCallEntry> actions, int start, int count,
            SessionContext session)
        {
            try
            {
                var r = TransactionBatch.Invoke(_tools, actions, start, count, session);
                if (r.Success) return r.Data as TransactionBatchResult;
                Log.Info($"[DryRun] Sin guardado conjunto ({r.Error}): se valida acción por acción.");
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] Excepción en el guardado conjunto: {ex.Message}. Se valida acción por acción.");
            }
            return null;
        }

        // Atributos globales que el lote creó de verdad (no los que ya existían).
        private static IEnumerable<string> CreatedAttributes(TransactionBatchResult batch)
        {
            var names = new List<string>();
            foreach (var data in batch.Results)
            {
                var jo = JObject.FromObject(data);
                var name = jo.Value<string>("attributeName");
                if (jo.Value<bool?>("attributeCreated") == true && !string.IsNullOrWhiteSpace(name))
                    names.Add(name);
            }
            return names;
        }
    }
}
