using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Validation;
using GxBrain.Sentinel.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>Niveles e índices en la validación en memoria.</summary>
    [TestFixture]
    public class InMemoryIndexLevelTests
    {
        private static readonly SessionContext Session = new SessionContext("test-mem-idx", "Data Source=test");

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

        // La validación en memoria falsa aplica las reglas reales de índices sobre una estructura fija.
        private sealed class FakeTools : IGxToolsWrapper
        {
            public readonly List<string> Calls = new List<string>();
            public Dictionary<string, object> MemoryParams;

            public ToolResult Invoke(string toolName, Dictionary<string, object> p, SessionContext session)
            {
                Calls.Add(toolName);
                if (toolName == DryRunSupport.ValidateInMemory)
                {
                    MemoryParams = p;
                    var indexes = ((IList<ToolCallEntry>)p["actions"]).Where(a => a.Tool == "table_manage_index");
                    var check = InMemoryIndexValidator.Check(indexes, Levels(), _ => false, _ => null);
                    return ToolResult.Ok(new InMemoryValidationResult
                    {
                        Status = check.Error != null ? InMemoryValidationResult.Rejected : InMemoryValidationResult.Valid,
                        Error = check.Error,
                        Conclusive = check.Error != null
                    });
                }
                if (toolName == DryRunSupport.DeleteTemporaries) return ToolResult.Ok(new List<string>());
                if (toolName == "check_object_exists") return ToolResult.Ok(new { exists = false, objectType = "unknown" });
                return ToolResult.Ok(new { ok = true });
            }

            public IEnumerable<string> GetAvailableToolNames() => new[] { "create_object", "delete_object", "check_object_exists" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName)
                => toolName == DryRunSupport.ValidateInMemory || toolName == DryRunSupport.DeleteTemporaries
                    ? new Stub(toolName) : null;
        }

        private static IList<ICollection<string>> Levels() => new List<ICollection<string>>
        {
            new[] { "PedidoId", "PedidoFecha" },
            new[] { "LineaId", "LineaCant", "PedidoId" }
        };

        private static ToolCallEntry A(string tool, params (string k, object v)[] ps)
            => new ToolCallEntry { Tool = tool, Parameters = ps.ToDictionary(x => x.k, x => x.v) };

        private static ToolCallEntry Index(string name, string columns, int level = 0, string action = "create")
            => A("table_manage_index", ("objectName", "Pedido"), ("objectType", "Transaction"),
                ("action", action), ("indexName", name), ("columns", columns), ("levelIndex", level));

        private static ToolCallEntry[] Plan(params ToolCallEntry[] indexes) => new[]
        {
            A("create_object", ("objectName", "Pedido"), ("objectType", "Transaction")),
            A("add_transaction_level", ("objectName", "Pedido"), ("objectType", "Transaction"),
                ("levelName", "Linea"), ("keyAttributeName", "LineaId")),
            A("add_transaction_attribute", ("objectName", "Pedido"), ("objectType", "Transaction"),
                ("attributeName", "LineaCant"), ("dataType", "Numeric"), ("levelIndex", 1))
        }.Concat(indexes).ToArray();

        [Test]
        public void NivelEIndice_SeValidanEnMemoria()
        {
            var tools = new FakeTools();
            var r = new DryRunEngine(tools).ValidateStrong(Session, Plan(Index("ILINEA", "PedidoId,LineaCant", 1)));

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(tools.Calls, Does.Not.Contain("create_object"));
            Assert.That(tools.Calls, Does.Not.Contain("table_manage_index"));
            var names = (IDictionary<string, string>)tools.MemoryParams["attributeTempNames"];
            Assert.That(names.Keys, Does.Contain("LineaId"));
        }

        [Test]
        public void IndiceConAtributoInexistente_ErrorSinTemporales()
        {
            var tools = new FakeTools();
            var r = new DryRunEngine(tools).ValidateStrong(Session, Plan(Index("IMALO", "NoExiste")));

            Assert.That(r.Executable, Is.False);
            Assert.That(string.Join(" ", r.Errores), Does.Contain("NoExiste"));
            Assert.That(tools.Calls, Does.Not.Contain("create_object"));
        }

        private static InMemoryIndexValidator.Result Check(Func<string, bool> exists, Func<string, string> owner,
            params ToolCallEntry[] actions)
            => InMemoryIndexValidator.Check(actions, Levels(), exists, owner);

        [Test]
        public void Reglas_DeIndices()
        {
            Func<string, bool> none = _ => false;
            Func<string, string> free = _ => null;

            Assert.That(Check(none, free, Index("I1", "PedidoFecha")).Error, Is.Null);
            Assert.That(Check(none, free, Index("1x", "PedidoFecha")).Error, Does.Contain("no es un nombre"));
            Assert.That(Check(none, free, Index("I1", "PedidoId,PedidoId")).Error, Does.Contain("repetido"));
            Assert.That(Check(none, free, Index("I1", "PedidoId"), Index("i1", "PedidoId")).Error, Does.Contain("dos veces"));
            Assert.That(Check(none, free, Index("I1", "PedidoId", 5)).Error, Does.Contain("Nivel 5"));
            Assert.That(Check(none, _ => "Otra", Index("I1", "PedidoId")).Error, Does.Contain("Otra"));
            // Columna de otro nivel que sí existe en la KB: se confirma con temporales.
            var outside = Check(_ => true, free, Index("I1", "LineaCant"));
            Assert.That(outside.Error, Is.Null);
            Assert.That(outside.Unsupported, Does.StartWith("columna-fuera-del-nivel"));
            Assert.That(Check(none, free, Index("I1", null, 0, "drop")).Unsupported, Is.Not.Null);
        }

        [Test]
        public void Elegibilidad_NivelEIndice()
        {
            var plan = Plan(Index("I1", "PedidoId"));
            Assert.That(InMemoryEligibility.FallbackReason("Pedido", "Transaction", plan, new ToolCallEntry[0]), Is.Null);
            Assert.That(InMemoryEligibility.FallbackReason("Pedido", "Transaction", plan, new[] { Index("i1", "X") }),
                Does.StartWith("indice-compartido-en-plan"));
        }
    }
}
