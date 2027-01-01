using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Sentinel.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>DryRun: siembra del temporal de una Transaction existente y atributos que se le quitan.</summary>
    [TestFixture]
    public class DryRunSeedingTests
    {
        private sealed class FakeKb : IGxToolsWrapper
        {
            public readonly List<KeyValuePair<string, Dictionary<string, object>>> Calls =
                new List<KeyValuePair<string, Dictionary<string, object>>>();

            public ToolResult Invoke(string toolName, Dictionary<string, object> p, SessionContext session)
            {
                Calls.Add(new KeyValuePair<string, Dictionary<string, object>>(toolName, new Dictionary<string, object>(p)));
                switch (toolName)
                {
                    case "get_transaction_levels":
                        return ToolResult.Ok(new { levels = new[] { new { levelName = "Pedido" } } });
                    case "get_transaction_attributes":
                        return ToolResult.Ok(new { attributes = new[]
                        {
                            new { name = "PedidoId", isPrimaryKey = true },
                            new { name = "ClienteId", isPrimaryKey = false }
                        } });
                    case "check_object_exists":
                        return ToolResult.Ok(new { exists = ((string)p["objectName"]) == "Pedido", objectType = "Transaction" });
                    default:
                        return ToolResult.Ok(new { ok = true });
                }
            }

            public Dictionary<string, object>[] Of(string tool) =>
                Calls.Where(c => c.Key == tool).Select(c => c.Value).ToArray();

            public IEnumerable<string> GetAvailableToolNames() => new[] { "create_object", "add_transaction_attribute",
                "remove_transaction_attribute", "delete_object", "check_object_exists" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;
        }

        [Test]
        public void TransaccionExistente_SiembraLaEstructuraYQuitaElAtributoConSuNombreReal()
        {
            var kb = new FakeKb();
            new DryRunEngine(kb).ValidateStrong(new SessionContext("test-seed", "Data Source=test"), new List<ToolCallEntry>
            {
                new ToolCallEntry
                {
                    Tool = "remove_transaction_attribute",
                    Parameters = new Dictionary<string, object>
                        { { "objectName", "Pedido" }, { "objectType", "Transaction" }, { "attributeName", "ClienteId" } }
                }
            });

            Assert.That(kb.Of("get_transaction_attributes").Single()["fromStructure"], Is.EqualTo(true));
            Assert.That(kb.Of("add_transaction_attribute").Select(p => p["attributeName"]), Does.Contain("ClienteId"));
            var removed = kb.Of("remove_transaction_attribute");
            Assert.That(removed.Select(p => p["attributeName"]), Is.All.EqualTo("ClienteId"));
            Assert.That(removed, Is.Not.Empty);
        }
    }
}
