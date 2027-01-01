using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Sentinel.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>DryRun: SubType Groups del plan creados como temporales antes de las transacciones que los usan.</summary>
    [TestFixture]
    public class SubtypeTempDryRunTests
    {
        private static readonly SessionContext Session = new SessionContext("test-subtype", "Data Source=test");

        // KB simulada: un atributo referenciado sin dataType tiene que existir.
        private sealed class SubtypeKb : IGxToolsWrapper
        {
            public readonly HashSet<string> Objects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Attributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> GroupsCreated = new List<string>();
            public string GroupError;

            public ToolResult Invoke(string toolName, Dictionary<string, object> p, SessionContext session)
            {
                var name = Get(p, "objectName");
                switch (toolName)
                {
                    case "create_object":
                        Objects.Add(name);
                        Attributes.Add(name + "Id");
                        return ToolResult.Ok(new { objectName = name });
                    case "create_subtype_group":
                    {
                        if (p.ContainsKey("validateOnly")) return ToolResult.Ok(new { validated = true });
                        if (GroupError != null) return ToolResult.Fail(GroupError);
                        foreach (var spec in Get(p, "subtypes").Split(','))
                        {
                            var parts = spec.Split(':').Select(x => x.Trim()).ToArray();
                            if (!Attributes.Contains(parts[1])) return ToolResult.Fail($"El supertipo '{parts[1]}' no existe.");
                            Attributes.Add(parts[0]);
                        }
                        Objects.Add(Get(p, "groupName"));
                        GroupsCreated.Add(Get(p, "groupName"));
                        return ToolResult.Ok(new { ok = true });
                    }
                    case "add_transaction_attribute":
                    {
                        var attr = Get(p, "attributeName");
                        if (Get(p, "dataType") == null && !Attributes.Contains(attr))
                            return ToolResult.Fail($"Atributo global '{attr}' no encontrado en la KB.");
                        return ToolResult.Ok(new { attributeName = attr, attributeCreated = Attributes.Add(attr) });
                    }
                    case "delete_object":
                        var set = Get(p, "objectType") == "Attribute" ? Attributes : Objects;
                        return set.Remove(name) ? ToolResult.Ok(new { deleted = name }) : ToolResult.Fail("no encontrado");
                    case "check_object_exists":
                        return ToolResult.Ok(new { exists = Objects.Contains(name) || Attributes.Contains(name), objectType = "Transaction" });
                    default:
                        return ToolResult.Ok(new { ok = true });
                }
            }

            private static string Get(Dictionary<string, object> p, string k) => p.TryGetValue(k, out var v) ? v?.ToString() : null;
            public IEnumerable<string> GetAvailableToolNames() => new[] { "create_object", "create_subtype_group",
                "add_transaction_attribute", "delete_object", "check_object_exists" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;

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

        [Test]
        public void GrupoDelPlan_ConSupertipoExistente_ValidaYLimpia()
        {
            var kb = new SubtypeKb();
            kb.Attributes.Add("CuentaId");
            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
                { Group("ProspectoCuenta", "ProspectoCuentaId:CuentaId"), CreateTrn("Prospecto"), Ref("Prospecto", "ProspectoCuentaId") });

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(kb.GroupsCreated, Has.Count.EqualTo(1));
            Assert.That(kb.Leftovers(), Is.Empty);
        }

        // El supertipo lo crea el plan, en un objeto posterior o en la misma transacción que usa el subtipo.
        [TestCase("Cuenta")]
        [TestCase("Prospecto")]
        public void GrupoDelPlan_ConSupertipoCreadoPorElPlan_Valida(string owner)
        {
            var kb = new SubtypeKb();
            var plan = new List<ToolCallEntry>
                { Group("Rol", "RolId:" + owner + "Id"), CreateTrn("Prospecto"), Ref("Prospecto", "RolId") };
            if (owner != "Prospecto") plan.Add(CreateTrn(owner));

            var r = new DryRunEngine(kb).ValidateStrong(Session, plan);

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(kb.Leftovers(), Is.Empty);
        }

        [Test]
        public void GrupoTemporalQueFalla_InformaElErrorDelGrupo()
        {
            var kb = new SubtypeKb { GroupError = "falla del grupo" };
            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
                { Group("Rol", "RolId:CuentaId"), CreateTrn("Prospecto"), Ref("Prospecto", "RolId") });

            Assert.That(r.Executable, Is.False);
            Assert.That(r.Errores, Is.EqualTo(new[] { "Group:Rol: falla del grupo" }));
            Assert.That(kb.Leftovers(), Is.Empty);
        }
    }
}
