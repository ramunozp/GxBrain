using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Plan real de 91 acciones, deserializado y agrupado como lo hace el coordinator.</summary>
    [TestFixture]
    public class PhaseRealPlanTests
    {
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;

        private static object Coordinator(string method, params object[] args)
        {
            var m = typeof(GxBrainCoordinator).GetMethod(method, Hidden);
            Assert.IsNotNull(m, method + " no encontrado por reflexión.");
            return m.Invoke(null, args);
        }

        private static List<ToolCallEntry> Plan()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("plan-crm-fases.json"))
            using (var reader = new StreamReader(stream))
                return (List<ToolCallEntry>)Coordinator("ExtractActionsFromArgs",
                    "{\"actions\":" + reader.ReadToEnd() + "}");
        }

        private static List<PhaseDefinition> Phases(List<ToolCallEntry> actions)
            => (List<PhaseDefinition>)Coordinator("BuildPhasesFromActions", actions, "es");

        private static string Read(ToolCallEntry a, string key)
            => a.Parameters.TryGetValue(key, out var v) ? v?.ToString() : null;

        [Test]
        public void ElCicloConElProcedimientoQuedaEnLaSegundaFase()
        {
            var actions = Plan();
            Assert.That(actions.Count, Is.EqualTo(91));

            var phases = Phases(actions);

            Assert.That(phases.Select(p => string.Join(",", p.ObjectNames)), Is.EqualTo(new[]
            {
                "CRM,EtapaOportunidad,TipoActividad,Vendedor,Producto,Cliente",
                "Oportunidad,Actividad,CrearSeguimiento"
            }));
        }

        // Orden de ejecución: las acciones de la fase en el orden del plan y reordenadas como en el coordinator.
        [TestCase(false)]
        [TestCase(true)]
        public void EnLaFase_LaLlamadaVaDespuesDeLoQueUsa(bool procedureFirst)
        {
            var actions = Plan();
            var owners = ActionTarget.AttributeOwnersInPlan(actions);
            var names = Phases(actions)[1].ObjectNames;
            var phase = actions.Where(a => names.Contains(ActionTarget.PhaseObjectOf(a, owners))).ToList();
            if (procedureFirst)
                phase = phase.OrderBy(a => ActionTarget.NameOf(a) == "CrearSeguimiento" && Read(a, "variableName") != null ? 0 : 1)
                    .ToList();

            var run = PhasePlanner.OrderGroupsBeforeUse(phase);

            Assert.That(run, Is.EquivalentTo(phase));
            var call = run.FindIndex(a => Read(a, "rule")?.StartsWith("CrearSeguimiento.Call") == true);
            var source = run.FindIndex(a => Read(a, "partName") == "SourcePart");
            var lastAttribute = run.FindLastIndex(a => ActionTarget.AddedAttributeName(a) != null);
            Assert.That(call, Is.EqualTo(run.Count - 1));
            Assert.That(source, Is.GreaterThan(lastAttribute));
            foreach (var variable in run.Where(a => Read(a, "basedOnAttribute") != null))
            {
                var attribute = Read(variable, "basedOnAttribute");
                var added = run.FindIndex(a => ActionTarget.AddedAttributeName(a) == attribute
                    || ActionTarget.AutoKeyAttributeName(a) == attribute);
                Assert.That(run.IndexOf(variable), Is.GreaterThan(added), attribute);
                Assert.That(source, Is.GreaterThan(run.IndexOf(variable)), attribute);
            }
        }
    }
}
