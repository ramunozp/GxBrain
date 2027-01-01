using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Sentinel.Execution;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Validar un plan que modifica objetos relacionados: se quita después del código nuevo, quien usa como tipo
    /// un objeto modificado enlaza con su temporal y nunca se escribe en la KB con un nombre real.
    /// </summary>
    [TestFixture]
    public class ModifiedTypeDryRunTests
    {
        private static readonly SessionContext Session = new SessionContext("test-modified", "Data Source=test");

        private sealed class FakeKb : IGxToolsWrapper
        {
            public readonly List<(string tool, Dictionary<string, object> pars)> Calls =
                new List<(string, Dictionary<string, object>)>();
            private readonly Dictionary<string, string> _existing = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            { { "Actividad", "Transaction" }, { "CrearSeguimiento", "Procedure" } };

            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            {
                Calls.Add((toolName, new Dictionary<string, object>(parameters)));
                string name = parameters.TryGetValue("objectName", out var n) ? n?.ToString() : null;
                switch (toolName)
                {
                    case "check_object_exists":
                        bool exists = _existing.TryGetValue(name, out var type);
                        return ToolResult.Ok(new { exists, objectType = type });
                    case "get_variables_part":
                        return ToolResult.Ok(new { variables = name == "CrearSeguimiento"
                            ? new object[] { new { name = "Actividad", typeName = "Actividad" } } : new object[0] });
                    case "get_transaction_attributes":
                        return ToolResult.Ok(new { attributes = new object[] { new { name = "ActividadId", isPrimaryKey = true } } });
                    case "get_transaction_levels":
                        return ToolResult.Ok(new { levels = new object[] { new { levelName = "Actividad" } } });
                    case "get_rules_part":
                        return ToolResult.Ok(new { rules = name == "Actividad" ? "NoAccept(ActividadId);" : "" });
                    case "get_events_part":
                        return ToolResult.Ok(new { events = "" });
                    default:
                        return ToolResult.Ok(new { ok = true });
                }
            }

            public IEnumerable<string> GetAvailableToolNames() => new List<string>
            {
                "create_object", "delete_object", "check_object_exists", "add_sdt_variable", "set_part_content",
                "add_transaction_attribute", "remove_transaction_attribute", "remove_variable", "update_object_property",
                "add_rule"
            };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;

            public string Temp(string real) => Calls.First(c => c.tool == "create_object"
                && ((string)c.pars["description"]).EndsWith(real)).pars["objectName"].ToString();
            public int Index(string tool, Func<Dictionary<string, object>, bool> match) =>
                Calls.FindIndex(c => c.tool == tool && match(c.pars));
        }

        private static ToolCallEntry Action(string tool, params object[] pairs)
        {
            var pars = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) pars[(string)pairs[i]] = pairs[i + 1];
            return new ToolCallEntry { Tool = tool, Parameters = pars };
        }

        private static ToolCallEntry Part(string name, string type, string part, string content) =>
            Action("set_part_content", "objectName", name, "objectType", type, "partName", part, "content", content);

        private static ToolCallEntry NewAttribute() => Action("add_transaction_attribute", "objectName", "Actividad",
            "objectType", "Transaction", "attributeName", "ActividadLugar", "dataType", "VarChar");

        private static FakeKb Run(params ToolCallEntry[] plan)
        {
            var kb = new FakeKb();
            var r = new DryRunEngine(kb).ValidateStrong(Session, plan.ToList());
            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            return kb;
        }

        [TestCase("remove_transaction_attribute", "attributeName", "Transaction", "RulesPart")]
        [TestCase("remove_variable", "variableName", "Procedure", "SourcePart")]
        public void Quitar_VaDespuesDelCodigoNuevo(string tool, string key, string type, string part)
        {
            var name = type == "Procedure" ? "CrearSeguimiento" : "Actividad";
            var kb = Run(
                Action(tool, "objectName", name, "objectType", type, key, "Viejo"),
                Part(name, type, part, "// nuevo"));

            Assert.That(kb.Index("set_part_content", p => (string)p["content"] == "// nuevo"),
                Is.LessThan(kb.Index(tool, p => true)));
        }

        [Test]
        public void VariableExistenteDeBcModificado_EnlazaConElTemporalYaCompleto()
        {
            var kb = Run(
                Part("CrearSeguimiento", "Procedure", "SourcePart",
                    "&Actividad.ActividadLugar = 'x'\n&Actividad.ActividadId = 1"),
                NewAttribute());

            var temp = kb.Temp("Actividad");
            var copy = kb.Index(InternalToolNames.CopyVariables, p => (string)p["sourceObjectName"] == "CrearSeguimiento");
            var map = JObject.Parse((string)kb.Calls[copy].pars["typeMap"]);
            Assert.That((string)map["Actividad"], Is.EqualTo(temp));
            Assert.That(kb.Index("add_transaction_attribute", p => (string)p["attributeName"] == "GxBTmp_ActividadLugar"),
                Is.InRange(0, copy));
            Assert.That(kb.Index("update_object_property", p => (string)p["objectName"] == temp
                && (string)p["propertyName"] == "BusinessComponent"), Is.InRange(0, copy));
            Assert.That(kb.Calls.Last(c => c.tool == "set_part_content").pars["content"],
                Is.EqualTo($"&Actividad.GxBTmp_ActividadLugar = 'x'\n&Actividad.{temp}Id = 1"));
        }

        [Test]
        public void ObjetoNuevoQueUsaUnBcModificado_EnlazaConElTemporal()
        {
            var kb = Run(
                Action("create_object", "objectName", "Nuevo", "objectType", "Procedure", "description", "Nuevo"),
                Action("add_sdt_variable", "objectName", "Nuevo", "objectType", "Procedure",
                    "variableName", "a", "sdtName", "Actividad"),
                NewAttribute());

            var variable = kb.Index("add_sdt_variable", p => true);
            Assert.That(kb.Calls[variable].pars["sdtName"], Is.EqualTo(kb.Temp("Actividad")));
            Assert.That(kb.Index("add_transaction_attribute", p => true), Is.LessThan(variable));
        }

        // La clave real en las reglas de su propia Transaction se rechazaba (src0236): el temporal usa '{temporal}Id'.
        [TestCase(false)]
        [TestCase(true)]
        public void ClaveRealEnElCodigoDeSuTransaccion_UsaLaDelTemporal(bool usedAsBc)
        {
            var plan = new List<ToolCallEntry>
            {
                Part("Actividad", "Transaction", "RulesPart",
                    "Serial(Linea, ActividadId, 1) if &ActividadId = 0 and ActividadId > 0;"),
                Action("add_rule", "objectName", "Actividad", "objectType", "Transaction", "rule", "NoAccept(ActividadId);"),
            };
            if (usedAsBc) plan.Add(Part("CrearSeguimiento", "Procedure", "SourcePart", "&Actividad.ActividadId = 1"));

            var kb = Run(plan.ToArray());

            var temp = kb.Temp("Actividad");
            var written = kb.Calls.Where(c => (c.tool == "set_part_content" || c.tool == "add_rule")
                    && (string)c.pars["objectName"] == temp)
                .Select(c => (string)(c.pars.ContainsKey("content") ? c.pars["content"] : c.pars["rule"])).ToList();
            Assert.That(written, Is.EquivalentTo(new[]
            {
                $"NoAccept({temp}Id);", $"NoAccept({temp}Id);",
                $"Serial(Linea, {temp}Id, 1) if &ActividadId = 0 and {temp}Id > 0;"
            }));
        }

        [Test]
        public void ValidarNuncaEscribeConNombreReal()
        {
            var kb = Run(NewAttribute(),
                Action("update_object_property", "objectName", "Actividad", "objectType", "Transaction",
                    "propertyName", "BusinessComponent", "propertyValue", "true"));

            var writes = kb.Calls.Where(c => !c.tool.StartsWith("get_") && c.tool != "check_object_exists"
                && c.tool != InternalToolNames.CopyVariables).ToList();
            Assert.That(writes.Where(c => c.pars.ContainsKey("objectName"))
                .Select(c => c.pars["objectName"].ToString()), Is.Not.Empty.And.All.StartWith("GxBTmp_"));
            Assert.That(writes.Where(c => c.pars.ContainsKey("attributeName"))
                .Select(c => c.pars["attributeName"].ToString()), Is.All.StartWith("GxBTmp_"));
        }
    }
}
