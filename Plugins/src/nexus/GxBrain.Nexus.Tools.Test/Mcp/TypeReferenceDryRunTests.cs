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
    /// Un tipo (SDT, BC, dominio) que el mismo plan crea existe en el DryRun con nombre temporal y en la raíz:
    /// las variables e items que lo usan tienen que apuntar a ese temporal.
    /// </summary>
    [TestFixture]
    public class TypeReferenceDryRunTests
    {
        private static readonly SessionContext Session = new SessionContext("test-types", "Data Source=test");

        private sealed class FakeKb : IGxToolsWrapper
        {
            public readonly List<(string tool, Dictionary<string, object> pars)> Calls =
                new List<(string, Dictionary<string, object>)>();

            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            {
                Calls.Add((toolName, new Dictionary<string, object>(parameters)));
                return toolName == "check_object_exists"
                    ? ToolResult.Ok(new { exists = false })
                    : ToolResult.Ok(new { ok = true });
            }

            public IEnumerable<string> GetAvailableToolNames() => new List<string>
            {
                "create_object", "delete_object", "check_object_exists", "add_variable", "add_sdt_variable",
                "add_sdt_item", "add_sdt_level", "add_external_method", "update_object_property", "set_part_content"
            };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;

            public Dictionary<string, object> Single(string tool) => Calls.Single(c => c.tool == tool).pars;
            public int IndexOf(string tool) => Calls.FindIndex(c => c.tool == tool);
            public string Temp(string type) => Calls
                .First(c => c.tool == "create_object" && (string)c.pars["objectType"] == type)
                .pars["objectName"].ToString();
        }

        private static ToolCallEntry Action(string tool, params object[] pairs)
        {
            var pars = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) pars[(string)pairs[i]] = pairs[i + 1];
            return new ToolCallEntry { Tool = tool, Parameters = pars };
        }

        private static ToolCallEntry Create(string name, string type) =>
            Action("create_object", "objectName", name, "objectType", type, "description", name, "module", "CRM");

        private static List<ToolCallEntry> Provider() => new List<ToolCallEntry>
        {
            Create("Actividad", "Transaction"),
            Action("update_object_property", "objectName", "Actividad", "objectType", "Transaction",
                "propertyName", "BusinessComponent", "propertyValue", "true"),
        };

        private static List<ToolCallEntry> Consumer() => new List<ToolCallEntry>
        {
            Create("CrearSeguimiento", "Procedure"),
            Action("add_sdt_variable", "objectName", "CrearSeguimiento", "objectType", "Procedure",
                "variableName", "Actividad", "sdtName", "Actividad", "sdtModule", "CRM"),
            Action("set_part_content", "objectName", "CrearSeguimiento", "objectType", "Procedure",
                "partName", "SourcePart", "content", "&Actividad = new()\n&Actividad.Save()"),
        };

        [TestCase(false)]
        [TestCase(true)]
        public void VariableDeBcDelPlan_ApuntaAlTemporal_YaConBusinessComponent(bool consumerFirst)
        {
            var plan = consumerFirst ? Consumer().Concat(Provider()) : Provider().Concat(Consumer());
            var kb = new FakeKb();

            var r = new DryRunEngine(kb).ValidateStrong(Session, plan.ToList());

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            var variable = kb.Single("add_sdt_variable");
            Assert.That(variable["sdtName"], Is.EqualTo(kb.Temp("Transaction")));
            Assert.That(variable.ContainsKey("sdtModule"), Is.False, "el temporal está en la raíz");
            Assert.That(variable["variableName"], Is.EqualTo("Actividad"));
            Assert.That(kb.IndexOf("update_object_property"), Is.LessThan(kb.IndexOf("add_sdt_variable")));
            Assert.That(kb.Single("set_part_content")["content"], Is.EqualTo("&Actividad = new()\n&Actividad.Save()"),
                "las variables no se renombran");
        }

        [Test]
        public void ItemDeSdtYDataType_ApuntanALosTemporales()
        {
            var kb = new FakeKb();
            var plan = new List<ToolCallEntry>
            {
                Create("Resumen", "SDT"),
                Action("add_sdt_item", "objectName", "Resumen", "objectType", "SDT", "itemName", "Lineas",
                    "basedOnSdt", "CRM.Linea", "sdtModule", "CRM"),
                Action("add_variable", "objectName", "Resumen", "objectType", "SDT", "variableName", "e",
                    "dataType", "Etapa"),
                Create("Linea", "SDT"),
                Create("Etapa", "Domain"),
            };

            var r = new DryRunEngine(kb).ValidateStrong(Session, plan);

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            string Temp(string desc) => kb.Calls.First(c => c.tool == "create_object"
                && (string)c.pars["description"] == desc).pars["objectName"].ToString();
            var item = kb.Single("add_sdt_item");
            Assert.That(item["basedOnSdt"], Is.EqualTo(Temp("Linea")));
            Assert.That(item.ContainsKey("sdtModule"), Is.False);
            Assert.That(kb.Single("add_variable")["dataType"], Is.EqualTo(Temp("Etapa")));
        }

        // Validar agregaba el nivel después de la variable que lo usa: rechazo falso.
        [Test]
        public void NivelDeSdt_ExisteAntesQueLaVariableQueLoUsa()
        {
            var kb = new FakeKb();
            var plan = new List<ToolCallEntry>
            {
                Create("Lista", "SDT"),
                Action("add_sdt_level", "objectName", "Lista", "objectType", "SDT", "levelName", "Lineas",
                    "isCollection", true, "collectionItemName", "Linea"),
                Create("Proc", "Procedure"),
                Action("add_sdt_variable", "objectName", "Proc", "objectType", "Procedure", "variableName", "Linea",
                    "sdtName", "Lista.Linea"),
            };

            var r = new DryRunEngine(kb).ValidateStrong(Session, plan);

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(kb.Single("add_sdt_variable")["sdtName"], Is.EqualTo(kb.Temp("SDT") + ".Linea"));
            Assert.That(kb.IndexOf("add_sdt_level"), Is.LessThan(kb.IndexOf("add_sdt_variable")));
        }

        // La variable del formulario se llama igual que un atributo que crea el plan.
        [Test]
        public void VariableEscapadaEnElFormulario_NoSeRenombra()
        {
            var kb = new FakeKb();
            var plan = new List<ToolCallEntry>
            {
                Create("Trn", "Transaction"),
                Create("Pantalla", "WebPanel"),
                Action("set_part_content", "objectName", "Pantalla", "objectType", "WebPanel", "partName", "EventsPart",
                    "content", "<data attribute=\"&amp;TrnId\" /><data attribute=\"TrnId\" />"),
            };

            new DryRunEngine(kb).ValidateStrong(Session, plan);

            Assert.That(kb.Single("set_part_content")["content"],
                Is.EqualTo("<data attribute=\"&amp;TrnId\" /><data attribute=\"" + kb.Temp("Transaction") + "Id\" />"));
        }

        [TestCase("Salida", true)]
        [TestCase("CRM.Salida", true)]
        [TestCase("Otro.Salida", false)]
        [TestCase("Salida de datos", false)]
        public void PropiedadQueApuntaAUnObjetoDelPlan_UsaElTemporal(string value, bool remapped)
        {
            var kb = new FakeKb();
            var plan = new List<ToolCallEntry>
            {
                Create("Salida", "SDT"),
                Create("Proveedor", "DataProvider"),
                Action("update_object_property", "objectName", "Proveedor", "objectType", "DataProvider",
                    "propertyName", "OutputSDT", "propertyValue", value),
            };

            new DryRunEngine(kb).ValidateStrong(Session, plan);

            Assert.That(kb.Single("update_object_property")["propertyValue"],
                Is.EqualTo(remapped ? kb.Temp("SDT") : value));
        }

        [Test]
        public void SdtDeOtroModulo_ConElMismoNombre_NoSeToca()
        {
            var kb = new FakeKb();
            var plan = Provider().Concat(Consumer()).ToList();
            plan.Single(a => a.Tool == "add_sdt_variable").Parameters["sdtModule"] = "OtroModulo";

            new DryRunEngine(kb).ValidateStrong(Session, plan);

            Assert.That(kb.Single("add_sdt_variable")["sdtName"], Is.EqualTo("Actividad"));
        }

        /// <summary>
        /// Un Procedure del plan llamado con su módulo ('Modulo.Llamado.Call') debe apuntar al temporal SIN
        /// módulo: el temporal vive en la raíz. Un calificador de otro módulo y uno dentro de un literal no se tocan.
        /// </summary>
        [Test]
        public void LlamadaConModuloDelPlan_QuitaElModuloAlTemporal()
        {
            var kb = new FakeKb();
            var plan = new List<ToolCallEntry>
            {
                Action("create_object", "objectName", "Llamado", "objectType", "Procedure", "description", "Llamado", "module", "Modulo"),
                Action("set_part_content", "objectName", "Llamado", "objectType", "Procedure",
                    "partName", "SourcePart", "content", "&x = 1"),
                Action("create_object", "objectName", "Interno", "objectType", "Procedure",
                    "description", "Interno", "module", "A.B"),
                Action("set_part_content", "objectName", "Interno", "objectType", "Procedure",
                    "partName", "SourcePart", "content", "&x = 1"),
                Action("create_object", "objectName", "Llamador", "objectType", "Procedure", "description", "Llamador", "module", "Modulo"),
                Action("set_part_content", "objectName", "Llamador", "objectType", "Procedure",
                    "partName", "SourcePart",
                    "content", "Modulo.Llamado.Call(&x)\nA.B.Interno.Call(&x)\n" +
                               "Otro.Llamado.Call(&x)\nMsg('Modulo.Llamado')"),
            };

            var r = new DryRunEngine(kb).ValidateStrong(Session, plan);

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            string Temp(string desc) => kb.Calls.First(c => c.tool == "create_object"
                && (string)c.pars["description"] == desc).pars["objectName"].ToString();
            string content = kb.Calls.Last(c => c.tool == "set_part_content"
                && (string)c.pars["objectName"] == Temp("Llamador")).pars["content"].ToString();
            string calleeTemp = Temp("Llamado");
            string nestedTemp = Temp("Interno");
            Assert.That(content, Does.StartWith(calleeTemp + ".Call(&x)"));
            Assert.That(content, Does.Contain(nestedTemp + ".Call(&x)").And.Not.Contain("A.B."));
            Assert.That(content, Does.Contain("Otro." + calleeTemp + ".Call(&x)"));
            Assert.That(content, Does.Contain("'Modulo.").And.Not.Contain("Modulo." + calleeTemp + ".Call"));
        }
    }
}
