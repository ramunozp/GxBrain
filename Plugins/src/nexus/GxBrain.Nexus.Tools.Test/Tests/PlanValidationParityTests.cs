using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Domains;
using GxBrain.Sentinel.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>La validación del plan rechaza lo mismo que la aplicación (planes reales de fixtures).</summary>
    [TestFixture]
    public class PlanValidationParityTests
    {
        private static readonly SessionContext Session = new SessionContext("test-paridad", "Data Source=test");

        private static List<ToolCallEntry> Plan(string fixture)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(fixture))
            using (var reader = new StreamReader(stream))
                return (List<ToolCallEntry>)typeof(GxBrainCoordinator)
                    .GetMethod("ExtractActionsFromArgs", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { "{\"actions\":" + reader.ReadToEnd() + "}" });
        }

        // Tools reales (solo se leen sus parámetros).
        private static Dictionary<string, IKbTool> RealTools()
            => typeof(KbToolBase).Assembly.GetTypes()
                .Where(t => !t.IsAbstract && typeof(KbToolBase).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null)
                .Select(t => (IKbTool)Activator.CreateInstance(t))
                .ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);

        [TestCase("plan-crm-fases.json")]
        [TestCase("plan-crm-ensayo10.json")]
        [TestCase("plan-crm-atributos.json")]
        public void LasAccionesTraenLosParametrosRequeridos(string fixture)
        {
            var tools = RealTools();
            foreach (var a in Plan(fixture))
                foreach (var p in tools[a.Tool].Parameters.Where(p => p.Required))
                    Assert.That(a.Parameters.TryGetValue(p.Name, out var v) && !string.IsNullOrWhiteSpace(v?.ToString()),
                        Is.True, $"{a.Tool} sin {p.Name}");
        }

        // Las comprobaciones de la validación no rechazan planes que se aplicaron bien.
        [TestCase("plan-crm-ensayo10.json")]
        [TestCase("plan-crm-atributos.json")]
        public void UnPlanRealCompletoPasaLaValidacion(string fixture)
        {
            var kb = new Kb();
            var result = new DryRunEngine(kb).ValidateStrong(Session, Plan(fixture));

            Assert.That(result.Errores, Is.Empty, string.Join(" | ", result.Errores));
            if (fixture == "plan-crm-atributos.json")
                Assert.That(kb.Properties.Where(p => new[] { "Domain", "Formula" }.Contains(p["propertyName"].ToString()))
                    .Select(p => p["objectName"].ToString()).ToList(), Has.Count.EqualTo(4).And.All.StartsWith("GxBTmp_"));
        }

        [Test]
        public void ElPlanDelEnsayo10SeAgrupaEnFasesSinPerderAcciones()
        {
            var actions = Plan("plan-crm-ensayo10.json");
            Assert.That(actions.Count, Is.EqualTo(80));

            var phases = (List<PhaseDefinition>)typeof(GxBrainCoordinator)
                .GetMethod("BuildPhasesFromActions", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { actions, "es" });
            var owners = ActionTarget.AttributeOwnersInPlan(actions);
            var names = new HashSet<string>(phases.SelectMany(p => p.ObjectNames), StringComparer.OrdinalIgnoreCase);

            Assert.That(actions.Where(a => !names.Contains(ActionTarget.PhaseObjectOf(a, owners))), Is.Empty);
            var run = PhasePlanner.OrderGroupsBeforeUse(actions);
            Assert.That(run, Is.EquivalentTo(actions));
        }

        [TestCase("Domain", true)]
        [TestCase("BasedOn", true)]
        [TestCase("DomainBasedOn", true)]
        [TestCase("Description", false)]
        [TestCase("Formula", false)]
        public void ReconoceElDominioDeUnAtributo(string property, bool expected)
            => Assert.That(AttributePropertyNames.IsDomain(property), Is.EqualTo(expected));

        [Test]
        public void NombreDeDominioYComparacionDeFormulas()
        {
            Assert.That(AttributePropertyNames.DomainName(" Domain:Mod.Estado "), Is.EqualTo("Mod.Estado"));
            Assert.That(AttributePropertyNames.SameFormula("Sum(Importe)", "sum( Importe )"), Is.True);
            Assert.That(AttributePropertyNames.SameFormula("A * B", null), Is.False);
        }

        // KB simulada: registra las propiedades que se prueban y sobre qué nombre.
        private sealed class Kb : IGxToolsWrapper
        {
            private readonly Dictionary<string, IKbTool> _tools = RealTools();
            public readonly List<Dictionary<string, object>> Properties = new List<Dictionary<string, object>>();
            public readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> DeletedOrder = new List<string>();
            public string RejectProperty;

            public ToolResult Invoke(string toolName, Dictionary<string, object> p, SessionContext session)
            {
                var name = Get(p, "objectName");
                switch (toolName)
                {
                    case "create_object":
                        Names.Add(name);
                        if (Get(p, "objectType") == "Transaction") Names.Add(name + "Id");
                        return ToolResult.Ok(new { objectName = name });
                    case "add_transaction_attribute":
                        var attr = Get(p, "attributeName");
                        return ToolResult.Ok(new { attributeName = attr, attributeCreated = Names.Add(attr) });
                    case "update_object_property":
                        Properties.Add(new Dictionary<string, object>(p));
                        return Get(p, "propertyName") == RejectProperty
                            ? ToolResult.Fail($"'{name}' rechazado") : ToolResult.Ok(new { ok = true });
                    case "delete_object":
                        DeletedOrder.Add(Get(p, "objectType"));
                        return Names.Remove(name) ? ToolResult.Ok(new { deleted = name }) : ToolResult.Fail("no encontrado");
                    case "check_object_exists":
                        return ToolResult.Ok(new { exists = Names.Contains(name) });
                    default:
                        return ToolResult.Ok(new { ok = true });
                }
            }

            private static string Get(Dictionary<string, object> p, string k) => p.TryGetValue(k, out var v) ? v?.ToString() : null;
            public IEnumerable<string> GetAvailableToolNames() => _tools.Keys;
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) =>
                toolName.StartsWith("dryrun_", StringComparison.Ordinal) ? null
                    : _tools.TryGetValue(toolName, out var t) ? t : null;
        }

        private static ToolCallEntry A(string tool, params (string k, object v)[] ps)
            => new ToolCallEntry { Tool = tool, Parameters = ps.ToDictionary(x => x.k, x => x.v) };

        private static List<ToolCallEntry> DomainPlan() => new List<ToolCallEntry>
        {
            A("create_object", ("objectName", "Etapa"), ("objectType", "Domain"), ("description", "d")),
            A("create_object", ("objectName", "Venta"), ("objectType", "Transaction"), ("description", "d")),
            A("add_transaction_attribute", ("objectName", "Venta"), ("objectType", "Transaction"),
                ("attributeName", "VentaEtapa"), ("dataType", "VarChar"), ("length", 3), ("description", "d"), ("columnTitle", "t")),
            A("update_object_property", ("objectName", "VentaEtapa"), ("objectType", "Attribute"),
                ("propertyName", "Domain"), ("propertyValue", "Mod.Etapa"))
        };

        [Test]
        public void ElDominioDeUnAtributoNuevoSeAsignaSobreLosTemporales()
        {
            var kb = new Kb();
            var result = new DryRunEngine(kb).ValidateStrong(Session, DomainPlan());

            Assert.That(result.Errores, Is.Empty);
            var update = kb.Properties.Single();
            Assert.That(update["objectName"].ToString(), Does.StartWith("GxBTmp_"));
            Assert.That(update["propertyValue"].ToString(), Does.StartWith("GxBTmp_"));
            Assert.That(update.ContainsKey("validateOnly"), Is.False);
            Assert.That(kb.DeletedOrder.LastIndexOf("Domain"), Is.GreaterThan(kb.DeletedOrder.LastIndexOf("Attribute")));
        }

        [Test]
        public void UnaPropiedadQueApplyRechazariaNoPasaLaValidacion()
        {
            var kb = new Kb { RejectProperty = "Domain" };
            var result = new DryRunEngine(kb).ValidateStrong(Session, DomainPlan());

            Assert.That(result.Executable, Is.False);
            Assert.That(result.Errores.Single(), Does.StartWith("Attribute:VentaEtapa:").And.Not.Contain("GxBTmp_"));
        }

        [Test]
        public void EnUnAtributoExistenteSoloSeComprueba()
        {
            var kb = new Kb();
            kb.Names.Add("Precio");
            var result = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
            {
                A("update_object_property", ("objectName", "Precio"), ("objectType", "Attribute"),
                    ("propertyName", "Formula"), ("propertyValue", "1 + 1"))
            });

            Assert.That(result.Errores, Is.Empty);
            Assert.That(kb.Properties.Single()["validateOnly"], Is.EqualTo(true));
        }

        [Test]
        public void FaltaUnParametroRequerido_NoValida()
        {
            var result = new DryRunEngine(new Kb()).ValidateStrong(Session, new List<ToolCallEntry>
            {
                A("add_transaction_attribute", ("objectName", "Venta"), ("objectType", "Transaction"),
                    ("attributeName", "VentaNota"), ("dataType", "VarChar"))
            });

            Assert.That(result.Executable, Is.False);
            Assert.That(result.Errores.Single(), Does.Contain("description").And.Contain("columnTitle"));
        }

        [Test]
        public void UnSupertipoQueNoExisteNiCreaElPlan_NoValida()
        {
            var result = new DryRunEngine(new Kb()).ValidateStrong(Session, new List<ToolCallEntry>
            {
                A("create_subtype_group", ("groupName", "Rol"), ("description", "d"), ("subtypes", "RolId:PersonaId"))
            });

            Assert.That(result.Errores, Has.Some.Contains("'PersonaId'"));
        }
    }
}
