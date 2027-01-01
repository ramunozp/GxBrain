using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Sentinel.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>DryRun: Transactions en memoria contra atributos y grupos temporales compartidos.</summary>
    [TestFixture]
    public class SharedTempsDryRunTests
    {
        private static readonly SessionContext Session = new SessionContext("test-shared", "Data Source=test");

        private sealed class Stub : IKbTool
        {
            public Stub(string name) { Name = name; }
            public string Name { get; }
            public string Description => string.Empty;
            public IReadOnlyList<ToolParameter> Parameters => new List<ToolParameter>();
            public IReadOnlyList<string> ApplicableTypes => null;
            public string RequiredPart => null;
            public bool IsReadOnly => true;
            public bool RequiresDiffApproval => false;
            public ToolResult Execute(SessionContext session, IReadOnlyDictionary<string, object> parameters) => ToolResult.Ok(null);
            public string DescribeAction(IReadOnlyDictionary<string, object> p) => Name;
        }

        private sealed class FakeKb : IGxToolsWrapper
        {
            public readonly HashSet<string> Objects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Attributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Calls = new List<string>();
            public readonly List<Dictionary<string, string>> SharedSeen = new List<Dictionary<string, string>>();
            public string GroupError;
            public string RejectObject;

            public ToolResult Invoke(string toolName, Dictionary<string, object> p, SessionContext session)
            {
                Calls.Add(toolName);
                var name = Get(p, "objectName");
                if (toolName == DryRunSupport.CreateTempAttributes)
                {
                    var created = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var item in (IList<TemporaryAttributeSpec>)p["items"])
                    {
                        Attributes.Add(item.TempName);
                        created[item.Name] = item.TempName;
                    }
                    return ToolResult.Ok(created);
                }
                if (toolName == DryRunSupport.ValidateInMemory)
                {
                    var shared = (Dictionary<string, string>)p["sharedAttributes"];
                    if (shared != null)
                    {
                        // Lo compartido tiene que existir mientras se valida.
                        Assert.That(shared.Values.All(Attributes.Contains), Is.True);
                        SharedSeen.Add(shared);
                    }
                    var status = name == RejectObject ? InMemoryValidationResult.Rejected : InMemoryValidationResult.Valid;
                    return ToolResult.Ok(new InMemoryValidationResult { Status = status, Error = "x" });
                }
                switch (toolName)
                {
                    case "create_object":
                        Objects.Add(name);
                        Attributes.Add(name + "Id");
                        return ToolResult.Ok(new { objectName = name });
                    case "create_subtype_group":
                        if (p.ContainsKey("validateOnly")) return ToolResult.Ok(new { validated = true });
                        if (GroupError != null) return ToolResult.Fail(GroupError);
                        foreach (var spec in Get(p, "subtypes").Split(','))
                        {
                            var parts = spec.Split(':').Select(x => x.Trim()).ToArray();
                            if (!Attributes.Contains(parts[1])) return ToolResult.Fail($"El supertipo '{parts[1]}' no existe.");
                            Attributes.Add(parts[0]);
                        }
                        Objects.Add(Get(p, "groupName"));
                        return ToolResult.Ok(new { ok = true });
                    case "add_transaction_attribute":
                        var attr = Get(p, "attributeName");
                        if (Get(p, "dataType") == null && !Attributes.Contains(attr))
                            return ToolResult.Fail($"Atributo global '{attr}' no encontrado en la KB.");
                        return ToolResult.Ok(new { attributeName = attr, attributeCreated = Attributes.Add(attr) });
                    case "delete_object":
                        var set = Get(p, "objectType") == "Attribute" ? Attributes : Objects;
                        return set.Remove(name) ? ToolResult.Ok(new { deleted = name }) : ToolResult.Fail("no encontrado");
                    case "check_object_exists":
                        return ToolResult.Ok(new { exists = Objects.Contains(name) || Attributes.Contains(name), objectType = "unknown" });
                    default:
                        return ToolResult.Ok(new { ok = true });
                }
            }

            private static string Get(Dictionary<string, object> p, string k) => p.TryGetValue(k, out var v) ? v?.ToString() : null;
            public IEnumerable<string> GetAvailableToolNames() => new[] { "create_object", "create_subtype_group",
                "add_transaction_attribute", "delete_object", "check_object_exists" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName)
                => toolName == DryRunSupport.ValidateInMemory || toolName == DryRunSupport.CreateTempAttributes
                    ? new Stub(toolName) : null;

            public IEnumerable<string> Leftovers() => Objects.Concat(Attributes)
                .Where(n => n.StartsWith("GxBTmp_", StringComparison.OrdinalIgnoreCase));
        }

        private static ToolCallEntry A(string tool, params (string k, object v)[] ps)
            => new ToolCallEntry { Tool = tool, Parameters = ps.ToDictionary(x => x.k, x => x.v) };

        private static ToolCallEntry CreateTrn(string n) => A("create_object", ("objectName", n), ("objectType", "Transaction"), ("description", "d"));
        private static ToolCallEntry Ref(string trn, string attr)
            => A("add_transaction_attribute", ("objectName", trn), ("objectType", "Transaction"), ("attributeName", attr));
        private static ToolCallEntry Group(string name, string subtypes)
            => A("create_subtype_group", ("groupName", name), ("description", "d"), ("subtypes", subtypes));

        private static DryRunResult Run(FakeKb kb, params ToolCallEntry[] plan)
            => new DryRunEngine(kb).ValidateStrong(Session, plan.ToList());

        [Test]
        public void GrupoYTransaccion_EnMemoria_ConGrupoTemporalYLimpieza()
        {
            var kb = new FakeKb();
            kb.Attributes.Add("CuentaId");
            var r = Run(kb, Group("Rol", "RolId:CuentaId"), CreateTrn("Prospecto"), Ref("Prospecto", "RolId"));

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(kb.Calls, Does.Contain("create_subtype_group"));
            Assert.That(kb.Calls, Does.Not.Contain("create_object"));
            Assert.That(kb.SharedSeen.Single().Keys, Is.EquivalentTo(new[] { "RolId" }));
            Assert.That(kb.Leftovers(), Is.Empty);
        }

        [Test]
        public void SupertipoCreadoPorElPlan_GrabaSoloElAtributo()
        {
            var kb = new FakeKb();
            var r = Run(kb, Group("Rol", "RolId:CuentaId"), CreateTrn("Prospecto"), Ref("Prospecto", "RolId"), CreateTrn("Cuenta"));

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(kb.Calls, Does.Not.Contain("create_object"));
            Assert.That(kb.SharedSeen.First().Keys, Is.EquivalentTo(new[] { "CuentaId", "RolId" }));
            Assert.That(kb.Leftovers(), Is.Empty);
        }

        [Test]
        public void ClaveDeOtraTransaccionDelPlan_EnMemoria()
        {
            var kb = new FakeKb();
            var r = Run(kb, CreateTrn("Pedido"), Ref("Pedido", "ClienteId"), CreateTrn("Cliente"));

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(kb.Calls, Does.Not.Contain("create_object"));
            Assert.That(kb.SharedSeen.First().Keys, Is.EquivalentTo(new[] { "ClienteId" }));
            Assert.That(kb.Leftovers(), Is.Empty);
        }

        [Test]
        public void RechazoEnMemoria_UsaTemporalesConSusProveedores()
        {
            var kb = new FakeKb { RejectObject = "Pedido" };
            var r = Run(kb, CreateTrn("Cliente"), CreateTrn("Pedido"), Ref("Pedido", "ClienteId"));

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(kb.Calls.Count(c => c == "create_object"), Is.EqualTo(2));
            Assert.That(kb.Leftovers(), Is.Empty);
        }

        [Test]
        public void GrupoQueFalla_InformaSoloElErrorDelGrupo()
        {
            var kb = new FakeKb { GroupError = "falla del grupo" };
            var r = Run(kb, Group("Rol", "RolId:CuentaId"), CreateTrn("Prospecto"), Ref("Prospecto", "RolId"));

            Assert.That(r.Errores, Is.EqualTo(new[] { "Group:Rol: falla del grupo" }));
            Assert.That(kb.Calls, Does.Not.Contain("create_object"));
            Assert.That(kb.Leftovers(), Is.Empty);
        }
    }
}
