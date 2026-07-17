using System;
using System.Linq;
using GxBrain.Nexus.Tools.Tools.Registry;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    // Necesita GeneXus instalado (AssemblyResolve hook en GxTestEnvironment).
    // Tests se marcan Inconclusive si GeneXus no está disponible.
    [TestFixture]
    public class ToolRegistryMetadataTests
    {
        private static readonly bool _gxAvailable = GxTestEnvironment.IsAvailable;

        private void SkipIfNoGx()
        {
            if (!_gxAvailable)
                Assert.Inconclusive("GeneXus no disponible — test omitido.");
        }

        [Test]
        public void Registry_HasAtLeast42Tools()
        {
            SkipIfNoGx();
            var registry = new ToolRegistry();
            Assert.That(registry.Count, Is.GreaterThanOrEqualTo(42),
                $"Se esperaban ≥42 tools, hay {registry.Count}.");
        }

        [Test]
        public void Registry_AllToolNamesAreUnique()
        {
            SkipIfNoGx();
            var registry = new ToolRegistry();
            var names    = registry.GetAll().Select(t => t.Name).ToList();
            var distinct = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Assert.That(distinct.Count, Is.EqualTo(names.Count),
                "Hay nombres de tool duplicados.");
        }

        [Test]
        public void Registry_AllToolsHaveNonEmptyName()
        {
            SkipIfNoGx();
            var registry = new ToolRegistry();
            foreach (var tool in registry.GetAll())
                Assert.That(string.IsNullOrWhiteSpace(tool.Name), Is.False,
                    "Tool con Name vacío encontrada.");
        }

        [Test]
        public void Registry_AllToolsHaveDescription()
        {
            SkipIfNoGx();
            var registry = new ToolRegistry();
            foreach (var tool in registry.GetAll())
                Assert.That(string.IsNullOrWhiteSpace(tool.Description), Is.False,
                    $"Tool '{tool.Name}' tiene Description vacía.");
        }

        [Test]
        public void Registry_AllToolsHaveParametersDefined()
        {
            SkipIfNoGx();
            var registry = new ToolRegistry();
            foreach (var tool in registry.GetAll())
                Assert.That(tool.Parameters, Is.Not.Null,
                    $"Tool '{tool.Name}' tiene Parameters null.");
        }

        [TestCase("create_object")]
        [TestCase("delete_object")]
        [TestCase("rename_object")]
        [TestCase("move_object_to_folder")]
        [TestCase("get_kb_info")]
        [TestCase("get_active_environment")]
        [TestCase("list_open_objects")]
        [TestCase("check_object_exists")]
        [TestCase("get_object_type")]
        [TestCase("get_object_context")]
        [TestCase("get_available_parts")]
        [TestCase("search_kb_objects")]
        [TestCase("list_objects_by_type")]
        [TestCase("get_object_properties")]
        [TestCase("open_kb_objects")]
        [TestCase("get_part_content")]
        [TestCase("get_source_part")]
        [TestCase("get_rules_part")]
        [TestCase("get_events_part")]
        [TestCase("get_variables_part")]
        [TestCase("validate_part_syntax")]
        [TestCase("set_part_content")]
        [TestCase("add_variable")]
        [TestCase("add_sdt_variable")]
        [TestCase("update_variable")]
        [TestCase("add_event")]
        [TestCase("add_rule")]
        [TestCase("update_object_property")]
        [TestCase("get_transaction_attributes")]
        [TestCase("add_transaction_attribute")]
        [TestCase("get_transaction_levels")]
        [TestCase("table_manage_index")]
        [TestCase("get_sdt_structure")]
        [TestCase("get_sdt_items")]
        [TestCase("add_sdt_item")]
        [TestCase("get_domain_values")]
        [TestCase("read_xpz")]
        [TestCase("export_objects_xpz")]
        [TestCase("export_refs_xpz")]
        [TestCase("import_xpz")]
        [TestCase("open_xpz_objects")]
        [TestCase("get_object_history")]
        [TestCase("get_object_version")]
        public void Registry_ContainsExpectedTool(string toolName)
        {
            SkipIfNoGx();
            var registry = new ToolRegistry();
            Assert.That(registry.Exists(toolName), Is.True,
                $"Tool '{toolName}' no está registrada.");
        }

        [Test]
        public void Registry_GetForObjectType_Procedure_HasCoreParts()
        {
            SkipIfNoGx();
            var registry = new ToolRegistry();
            var names    = registry.GetForObjectType("Procedure").Select(t => t.Name).ToList();
            Assert.That(names, Does.Contain("get_source_part"));
            Assert.That(names, Does.Contain("get_variables_part"));
            Assert.That(names, Does.Contain("add_variable"));
            Assert.That(names, Does.Contain("add_rule"));
            Assert.That(names, Does.Contain("set_part_content"));
        }

        [Test]
        public void Registry_GetForObjectType_Transaction_HasTableAndEvents()
        {
            SkipIfNoGx();
            var registry = new ToolRegistry();
            var names    = registry.GetForObjectType("Transaction").Select(t => t.Name).ToList();
            Assert.That(names, Does.Contain("get_transaction_attributes"));
            Assert.That(names, Does.Contain("add_transaction_attribute"));
            Assert.That(names, Does.Contain("get_events_part"));
            Assert.That(names, Does.Contain("add_event"));
        }

        [Test]
        public void Registry_GetForObjectType_SDT_HasSdtTools()
        {
            SkipIfNoGx();
            var registry = new ToolRegistry();
            var names    = registry.GetForObjectType("SDT").Select(t => t.Name).ToList();
            Assert.That(names, Does.Contain("get_sdt_structure"));
            Assert.That(names, Does.Contain("get_sdt_items"));
            Assert.That(names, Does.Contain("add_sdt_item"));
        }

        [Test]
        public void Registry_GetForPart_VariablesPart_HasMultipleTools()
        {
            SkipIfNoGx();
            var registry = new ToolRegistry();
            var tools    = registry.GetForPart("VariablesPart");
            Assert.That(tools.Count, Is.GreaterThanOrEqualTo(3),
                "Deben haber ≥3 tools que requieren VariablesPart.");
        }

        [Test]
        public void Registry_WriteTools_AreNotReadOnly()
        {
            SkipIfNoGx();
            var registry   = new ToolRegistry();
            var writeTools = new[]
            {
                "create_object", "delete_object", "rename_object",
                "set_part_content", "add_variable", "add_event", "add_rule"
            };
            foreach (var name in writeTools)
            {
                var tool = registry.Get(name);
                Assert.That(tool, Is.Not.Null, $"Tool '{name}' no encontrada.");
                Assert.That(tool.IsReadOnly, Is.False, $"Tool '{name}' debe ser IsReadOnly=false.");
            }
        }

        [Test]
        public void Registry_ReadTools_AreReadOnly()
        {
            SkipIfNoGx();
            var registry  = new ToolRegistry();
            var readTools = new[]
            {
                "get_kb_info", "get_source_part", "check_object_exists",
                "list_objects_by_type", "search_kb_objects"
            };
            foreach (var name in readTools)
            {
                var tool = registry.Get(name);
                Assert.That(tool, Is.Not.Null, $"Tool '{name}' no encontrada.");
                Assert.That(tool.IsReadOnly, Is.True, $"Tool '{name}' debe ser IsReadOnly=true.");
            }
        }
    }
}
