using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Sentinel.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Bug del informe: un plan que crea un módulo (o carpeta) y mueve un objeto a él colgaba en el DryRun
    /// porque 'targetFolder' no se traducía al nombre temporal del módulo del sandbox. Con el fix, el DryRun
    /// pasa sin corrección interna y los temporales (módulo + transacción anidada) se borran.
    /// </summary>
    [TestFixture]
    public class MoveToNewModuleDryRunTests
    {
        private static readonly SessionContext Session = new SessionContext("test-move", "Data Source=test");

        // KB simulada: create_object "existe" el objeto; move_object_to_folder busca el destino por nombre
        // EXACTO (igual que MoveObjectToFolderTool real) y falla si no lo encuentra; delete_object lo quita.
        private sealed class FakeKb : IGxToolsWrapper
        {
            public readonly List<(string tool, Dictionary<string, object> pars)> Calls = new List<(string, Dictionary<string, object>)>();
            public readonly List<string> Created = new List<string>();
            private readonly HashSet<string> _objects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            {
                Calls.Add((toolName, new Dictionary<string, object>(parameters)));
                string name = parameters.TryGetValue("objectName", out var n) ? n?.ToString() : null;
                switch (toolName)
                {
                    case "create_object":
                        if (!string.IsNullOrEmpty(name)) { _objects.Add(name); Created.Add(name); }
                        return ToolResult.Ok(new { created = name });
                    case "move_object_to_folder":
                        string folder = parameters.TryGetValue("targetFolder", out var f) ? f?.ToString() : null;
                        if (string.IsNullOrEmpty(folder) || !_objects.Contains(folder))
                            return ToolResult.Fail($"Carpeta/módulo '{folder}' no encontrado en la KB.");
                        return ToolResult.Ok(new { movedTo = folder });
                    case "delete_object":
                        if (!string.IsNullOrEmpty(name)) _objects.Remove(name);
                        return ToolResult.Ok(new { deleted = name });
                    case "check_object_exists":
                        return ToolResult.Ok(new { exists = !string.IsNullOrEmpty(name) && _objects.Contains(name) });
                    default:
                        return ToolResult.Ok(new { ok = true });
                }
            }

            public IEnumerable<string> GetAvailableToolNames() =>
                new List<string> { "create_object", "move_object_to_folder", "delete_object", "check_object_exists" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;

            public Dictionary<string, object> LastMove =>
                Calls.Where(c => c.tool == "move_object_to_folder").Select(c => c.pars).LastOrDefault();
            public List<string> Deleted =>
                Calls.Where(c => c.tool == "delete_object")
                     .Select(c => c.pars.TryGetValue("objectName", out var o) ? o?.ToString() : null).ToList();
        }

        private static List<ToolCallEntry> Plan(string containerType) => new List<ToolCallEntry>
        {
            new ToolCallEntry { Tool = "create_object", Parameters = new Dictionary<string, object>
                { { "objectName", "Mod" }, { "objectType", containerType }, { "description", "Contenedor nuevo" } } },
            new ToolCallEntry { Tool = "create_object", Parameters = new Dictionary<string, object>
                { { "objectName", "Trn" }, { "objectType", "Transaction" }, { "description", "Transacción a mover" } } },
            new ToolCallEntry { Tool = "move_object_to_folder", Parameters = new Dictionary<string, object>
                { { "objectName", "Trn" }, { "objectType", "Transaction" }, { "targetFolder", "Mod" } } },
        };

        [TestCase("Module")]
        [TestCase("Folder")]
        public void CrearContenedorYMover_ElDryRunPasa_SinNombreRealEnTargetFolder(string containerType)
        {
            var kb = new FakeKb();
            var r = new DryRunEngine(kb).ValidateStrong(Session, Plan(containerType));

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));

            var move = kb.LastMove;
            Assert.That(move, Is.Not.Null, "no se ejecutó move_object_to_folder en el DryRun");
            var target = move["targetFolder"]?.ToString();
            // El fix: targetFolder se tradujo al nombre temporal del contenedor del sandbox (no el real).
            Assert.That(target, Is.Not.EqualTo("Mod"), "targetFolder quedó con el nombre real: no se remapeó");
            Assert.That(kb.Created, Does.Contain(target), "targetFolder no apunta a un objeto creado en el sandbox");
        }

        [Test]
        public void CrearModuloYMover_LimpiaLosTemporales_ModuloYTransaccion()
        {
            var kb = new FakeKb();
            new DryRunEngine(kb).ValidateStrong(Session, Plan("Module"));

            // Todo lo que el DryRun creó como temporal se borra al terminar (módulo + transacción anidada).
            foreach (var temp in kb.Created)
                Assert.That(kb.Deleted, Does.Contain(temp), $"el temporal '{temp}' no se borró al terminar el DryRun");
        }
    }
}
