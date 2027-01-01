using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GxBrain.Core.Models;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Datos comunes de las pruebas de la guía: plan de ejemplo embebido y acciones armadas a mano.</summary>
    internal static class GuidedPlanFixture
    {
        /// <summary>Plan de ejemplo de 141 acciones (CRM), embebido como recurso de prueba.</summary>
        public static List<ToolCallEntry> RealPlan()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("plan-crm-bae9a774.json"))
            using (var reader = new StreamReader(stream))
                return JObject.Parse(reader.ReadToEnd())["acciones"].ToObject<List<ToolCallEntry>>();
        }

        /// <summary>Acción con los parámetros dados.</summary>
        public static ToolCallEntry A(string tool, params (string k, object v)[] pars)
        {
            var d = new Dictionary<string, object>();
            foreach (var p in pars) d[p.k] = p.v;
            return new ToolCallEntry { Tool = tool, Parameters = d };
        }

        /// <summary>Acciones de una lista, en orden.</summary>
        public static List<ToolCallEntry> Acciones(params ToolCallEntry[] items) => new List<ToolCallEntry>(items);
    }
}
