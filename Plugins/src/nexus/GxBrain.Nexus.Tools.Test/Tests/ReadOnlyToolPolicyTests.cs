using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Tools.Tools.Crud;
using GxBrain.Nexus.Tools.Tools.Registry;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Solo lectura: la regla vive en ReadOnlyToolPolicy y la aplica el envoltorio GxToolsWrapper.</summary>
    [TestFixture]
    public class ReadOnlyToolPolicyTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        // Escritura real sustituida: cuenta las ejecuciones para comprobar que con solo lectura no se llama.
        private sealed class CountingCreate : CreateObjectTool
        {
            public int Calls;
            protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> p)
            {
                Calls++;
                return ToolResult.Ok(new { created = true });
            }
        }

        // Parámetros obligatorios de create_object (si faltan, KbToolBase rechaza antes de ejecutar).
        private static Dictionary<string, object> CrearParams() => new Dictionary<string, object>
        {
            ["objectType"] = "Procedure", ["objectName"] = "PruebaSoloLectura", ["description"] = "Prueba",
        };

        private static IEnumerable<string> AllRegisteredNames()
        {
            // Incluye las internas (GetAll las omite).
            var registry = new ToolRegistry();
            var tools = (Dictionary<string, IKbTool>)typeof(ToolRegistry).GetField("_tools", Private).GetValue(registry);
            return tools.Keys.ToList();
        }

        [Test]
        public void TodasLasToolsDelRegistro_EstanClasificadas()
        {
            var sinClasificar = AllRegisteredNames()
                .Where(n => !ReadOnlyToolPolicy.AllowedReadTools.Contains(n) && !ReadOnlyToolPolicy.KnownWriteTools.Contains(n))
                .OrderBy(n => n).ToList();
            Assert.That(sinClasificar, Is.Empty, "Tools sin clasificar para solo lectura: " + string.Join(", ", sinClasificar));
        }

        [Test]
        public void Lectura_SeAcepta_EscrituraYDesconocidaSeRechaza()
        {
            Assert.That(ReadOnlyToolPolicy.Check("get_source_part", new Dictionary<string, object>()), Is.Null);
            Assert.That(ReadOnlyToolPolicy.Check("create_object", new Dictionary<string, object>()), Is.Not.Null);
            Assert.That(ReadOnlyToolPolicy.Check("tool_que_no_existe", new Dictionary<string, object>()), Is.Not.Null);
            Assert.That(ReadOnlyToolPolicy.Check("", new Dictionary<string, object>()), Is.Not.Null);
        }

        [Test]
        public void ValidatePartSyntax_SinPendingVariables_SeAcepta_ConElloSeRechaza()
        {
            var sin = new Dictionary<string, object> { ["objectName"] = "X" };
            var con = new Dictionary<string, object> { ["objectName"] = "X", ["pendingVariables"] = "[{\"variableName\":\"&a\"}]" };
            var vacio = new Dictionary<string, object> { ["pendingVariables"] = "[]" };
            Assert.That(ReadOnlyToolPolicy.Check("validate_part_syntax", sin), Is.Null);
            Assert.That(ReadOnlyToolPolicy.Check("validate_part_syntax", vacio), Is.Null);
            Assert.That(ReadOnlyToolPolicy.Check("validate_part_syntax", con), Is.Not.Null);
        }

        [Test]
        public void TableManageIndex_SoloListaSeAcepta()
        {
            Assert.That(ReadOnlyToolPolicy.Check("table_manage_index", new Dictionary<string, object> { ["action"] = "list" }), Is.Null);
            Assert.That(ReadOnlyToolPolicy.Check("table_manage_index", new Dictionary<string, object> { ["action"] = "create" }), Is.Not.Null);
        }

        [Test]
        public void Envoltorio_ConSoloLectura_NoEjecutaEscritura()
        {
            var registry = new ToolRegistry();
            var tools = (Dictionary<string, IKbTool>)typeof(ToolRegistry).GetField("_tools", Private).GetValue(registry);
            var fake = new CountingCreate();
            tools["create_object"] = fake;
            var wrapper = new GxToolsWrapper(registry, null, () => true);

            var result = wrapper.Invoke("create_object", CrearParams(), new SessionContext("test", "Data Source=test"));

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("Modo solo lectura activado"));
            Assert.That(fake.Calls, Is.EqualTo(0));
        }

        [Test]
        public void Envoltorio_SinSoloLectura_EjecutaComoAntes()
        {
            var registry = new ToolRegistry();
            var tools = (Dictionary<string, IKbTool>)typeof(ToolRegistry).GetField("_tools", Private).GetValue(registry);
            var fake = new CountingCreate();
            tools["create_object"] = fake;
            var wrapper = new GxToolsWrapper(registry, null, () => false);

            var result = wrapper.Invoke("create_object", CrearParams(), new SessionContext("test", "Data Source=test"));

            Assert.That(result.Success, Is.True);
            Assert.That(fake.Calls, Is.EqualTo(1));
        }
    }
}
