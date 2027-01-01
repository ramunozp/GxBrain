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
    /// Validar un plan traduce a temporal todos los nombres que el plan hace existir y nunca escribe en la KB
    /// con un nombre real.
    /// </summary>
    [TestFixture]
    public class PlanNameTranslationDryRunTests
    {
        private static readonly SessionContext Session = new SessionContext("test-names", "Data Source=test");

        private sealed class FakeKb : IGxToolsWrapper
        {
            public readonly List<(string tool, Dictionary<string, object> pars)> Calls =
                new List<(string, Dictionary<string, object>)>();
            public readonly HashSet<string> Existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            {
                Calls.Add((toolName, new Dictionary<string, object>(parameters)));
                if (toolName == "add_theme_color")
                {
                    Existing.Add(parameters["objectName"] + "Palette");
                    Existing.Add(parameters["colorName"].ToString());
                }
                if (toolName == "delete_object") Existing.Remove(parameters["objectName"].ToString());
                if (toolName != "check_object_exists") return ToolResult.Ok(new { ok = true });
                bool exists = Existing.Contains(parameters["objectName"].ToString());
                return ToolResult.Ok(new { exists, objectType = exists ? "Procedure" : null });
            }

            public IEnumerable<string> GetAvailableToolNames() => new List<string>
            {
                "create_object", "delete_object", "check_object_exists", "rename_object", "set_part_content",
                "add_dataselector_condition", "add_menu_option", "add_urlrewrite_rule", "add_transaction_attribute",
                "add_transaction_level", "remove_transaction_attribute", "suggest_code_hunks",
                "add_theme_color"
            };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;

            public Dictionary<string, object> Single(string tool) => Calls.Single(c => c.tool == tool).pars;
            public int IndexOf(string tool) => Calls.FindIndex(c => c.tool == tool);
            public string Temp(string desc) => Calls.First(c => c.tool == "create_object"
                && (string)c.pars["description"] == desc).pars["objectName"].ToString();
            public bool Deleted(string name) => Calls.Any(c => c.tool == "delete_object"
                && (string)c.pars["objectName"] == name);
        }

        private static ToolCallEntry Action(string tool, params object[] pairs)
        {
            var pars = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) pars[(string)pairs[i]] = pairs[i + 1];
            return new ToolCallEntry { Tool = tool, Parameters = pars };
        }

        private static ToolCallEntry Create(string name, string type) =>
            Action("create_object", "objectName", name, "objectType", type, "description", name);

        private static FakeKb Run(FakeKb kb, params ToolCallEntry[] plan)
        {
            var r = new DryRunEngine(kb).ValidateStrong(Session, plan.ToList());
            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            return kb;
        }

        // El color crea una paleta aparte: validar la dejaba en la KB y la siguiente validación fallaba.
        [Test]
        public void ColorDeTheme_NoDejaLaPaletaTemporal()
        {
            var kb = Run(new FakeKb(),
                Create("Tema", "Theme"),
                Action("add_theme_color", "objectName", "Tema", "objectType", "Theme", "colorName", "Principal", "colorHex", "#0078D7"));
            Assert.That(kb.Existing, Is.Empty);
            Assert.That(kb.Deleted("TemaPalette") || kb.Deleted("Principal"), Is.False, "nunca borra con nombre real");
            Assert.That(kb.Single("add_theme_color")["colorName"], Is.EqualTo("GxBTmp_Principal"));
        }

        [Test]
        public void Renombrar_UsaTemporalParaElNombreNuevo_YBorraLosDos()
        {
            var kb = Run(new FakeKb(),
                Create("Viejo", "Procedure"),
                Action("rename_object", "objectName", "Viejo", "objectType", "Procedure", "newObjectName", "Nuevo"),
                Action("set_part_content", "objectName", "Nuevo", "objectType", "Procedure",
                    "partName", "SourcePart", "content", "&x = 1"),
                Create("Otro", "Procedure"),
                Action("set_part_content", "objectName", "Otro", "objectType", "Procedure",
                    "partName", "SourcePart", "content", "Nuevo.Call()"));

            var newName = kb.Single("rename_object")["newObjectName"].ToString();
            Assert.That(newName, Is.EqualTo("GxBTmp_Nuevo"));
            var parts = kb.Calls.Where(c => c.tool == "set_part_content").Select(c => c.pars).ToList();
            Assert.That(parts.Select(p => (string)p["objectName"]), Does.Contain(newName));
            Assert.That(parts.Select(p => (string)p["content"]), Does.Contain(newName + ".Call()"));
            Assert.That(kb.Calls.Where(c => c.tool != "check_object_exists")
                .SelectMany(c => c.pars.Where(p => p.Key == "objectName" || p.Key == "newObjectName"))
                .Select(p => p.Value.ToString()), Is.All.StartWith("GxBTmp_"));
            int renamed = kb.IndexOf("rename_object");
            foreach (var name in new[] { kb.Temp("Viejo"), newName })
                Assert.That(kb.Calls.Skip(renamed + 1).Any(c => c.tool == "delete_object"
                    && (string)c.pars["objectName"] == name), Is.True, name);
        }

        [Test]
        public void Renombrar_AUnNombreOcupado_NoValida()
        {
            var kb = new FakeKb();
            kb.Existing.Add("Ocupado");
            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
            {
                Create("Viejo", "Procedure"),
                Action("rename_object", "objectName", "Viejo", "objectType", "Procedure", "newObjectName", "Ocupado"),
            });

            Assert.That(r.Executable, Is.False);
            Assert.That(kb.Calls.Any(c => c.tool == "rename_object"), Is.False);
        }

        [Test]
        public void CondicionDeDataSelector_UsaLosAtributosTemporales()
        {
            var kb = Run(new FakeKb(),
                Create("Cliente", "Transaction"),
                Create("Selector", "DataSelector"),
                Action("add_dataselector_condition", "objectName", "Selector", "objectType", "DataSelector",
                    "condition", "ClienteId > 0 and OtroAtt = &ClienteId"));

            Assert.That(kb.Single("add_dataselector_condition")["condition"],
                Is.EqualTo(kb.Temp("Cliente") + "Id > 0 and OtroAtt = &ClienteId"));
        }

        [TestCase("add_menu_option", "Menu", "Pantalla", true)]
        [TestCase("add_menu_option", "Menu", "CRM.Pantalla", true)]
        [TestCase("add_menu_option", "Menu", "Existente", false)]
        [TestCase("add_urlrewrite_rule", "URLRewrite", "Pantalla", true)]
        [TestCase("add_urlrewrite_rule", "URLRewrite", "Existente", false)]
        public void Destino_DelPlan_UsaElTemporal_YSeCreaAntes(string tool, string type, string target, bool planned)
        {
            var screen = Create("Pantalla", "WebPanel");
            screen.Parameters["module"] = "CRM";
            var kb = Run(new FakeKb(),
                Create("Contenedor", type),
                Action(tool, "objectName", "Contenedor", "objectType", type, "targetObject", target),
                screen);

            Assert.That(kb.Single(tool)["targetObject"], Is.EqualTo(planned ? kb.Temp("Pantalla") : target));
            var creates = kb.Calls.Where(c => c.tool == "create_object")
                .Select(c => (string)c.pars["description"]).ToList();
            if (planned) Assert.That(creates, Is.EqualTo(new[] { "Pantalla", "Contenedor" }));
        }

        [Test]
        public void ClaveDeNivelNueva_NoSeCreaConSuNombreReal()
        {
            var kb = new FakeKb();
            kb.Existing.Add("ProductoId");
            Run(kb,
                Create("Pedido", "Transaction"),
                Action("add_transaction_level", "objectName", "Pedido", "objectType", "Transaction",
                    "levelName", "Linea", "keyAttributeName", "LineaId"),
                Action("add_transaction_level", "objectName", "Pedido", "objectType", "Transaction",
                    "levelName", "Producto", "keyAttributeName", "ProductoId"));

            Assert.That(kb.Calls.Where(c => c.tool == "add_transaction_level")
                    .Select(c => (string)c.pars["keyAttributeName"]),
                Is.EqualTo(new[] { "GxBTmp_LineaId", "ProductoId" }));
            Assert.That(kb.Deleted("GxBTmp_LineaId"), Is.True);
            Assert.That(kb.Deleted("ProductoId"), Is.False);
        }

        [Test]
        public void QuitarAtributoExistente_NoBorraElGlobal()
        {
            var kb = new FakeKb();
            kb.Existing.Add("Cosa");
            new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
            {
                Action("remove_transaction_attribute", "objectName", "Cosa", "objectType", "Transaction",
                    "attributeName", "Nota", "deleteGlobal", true),
            });

            Assert.That(kb.Single("remove_transaction_attribute")["deleteGlobal"], Is.EqualTo(false));
        }

        [Test]
        public void Hunks_UsanLosNombresTemporales()
        {
            var kb = Run(new FakeKb(),
                Create("Cliente", "Transaction"),
                Create("Proc", "Procedure"),
                Action("suggest_code_hunks", "objectName", "Proc", "objectType", "Procedure", "partName", "SourcePart",
                    "hunks", "[{\"op\":\"insert_after\",\"anchor\":\"x\",\"content\":\"&a = 1\\nClienteId = &a\"}]"));

            Assert.That(kb.Single("suggest_code_hunks")["hunks"].ToString(),
                Does.Contain(kb.Temp("Cliente") + "Id = &a"));
        }
    }
}
