using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Agrupación con subniveles y Business Component, sobre la forma de dos planes reales (CRM).
    /// </summary>
    [TestFixture]
    public class TransactionBatchLevelsTests
    {
        private static ToolCallEntry A(string tool, params (string k, object v)[] ps)
            => new ToolCallEntry { Tool = tool, Parameters = ps.ToDictionary(x => x.k, x => x.v) };

        private static ToolCallEntry Create(string n, string type = "Transaction")
            => A("create_object", ("objectName", n), ("objectType", type), ("description", "d"));

        private static IEnumerable<ToolCallEntry> Attrs(string trn, int level, params string[] names)
            => names.Select(a => A("add_transaction_attribute", ("objectName", trn), ("objectType", "Transaction"),
                ("attributeName", a), ("levelIndex", level)));

        private static ToolCallEntry Level(string trn, string level, string key)
            => A("add_transaction_level", ("objectName", trn), ("objectType", "Transaction"), ("levelName", level),
                ("keyAttributeName", key), ("description", "d"));

        private static ToolCallEntry Rules(string trn)
            => A("set_part_content", ("objectName", trn), ("objectType", "Transaction"), ("partName", "RulesPart"), ("content", "r;"));

        private static ToolCallEntry Property(string obj, string type, string name, string value)
            => A("update_object_property", ("objectName", obj), ("objectType", type), ("propertyName", name), ("propertyValue", value));

        private static ToolCallEntry Variable(string obj) => A("add_variable", ("objectName", obj), ("objectType", "Transaction"), ("variableName", "v"));

        // Guardados de cada Transaction: un lote es uno; cada acción suelta sobre ella, otro.
        private static int Saves(IList<ToolCallEntry> plan)
        {
            int saves = 0;
            for (int i = 0; i < plan.Count; i++)
            {
                int count = TransactionBatch.Length(plan, i);
                if (count > 1) { saves++; i += count - 1; continue; }
                var p = plan[i].Parameters;
                if (p.TryGetValue("objectType", out var t) && (string)t == "Transaction") saves++;
            }
            return saves;
        }

        private static List<ToolCallEntry> Plan2()
        {
            var plan = new List<ToolCallEntry> { Create("Vendedor") };
            plan.AddRange(Attrs("Vendedor", 0, "VendedorId", "VendedorNombre", "VendedorEmail"));
            plan.Add(Rules("Vendedor"));
            plan.Add(Create("Cliente"));
            plan.AddRange(Attrs("Cliente", 0, "ClienteId", "ClienteNombre", "ClienteIdFiscal", "ClienteTelefono",
                "ClienteEmail", "ClienteDireccion", "ClienteUltContacto"));
            plan.Add(Level("Cliente", "Contacto", "ClienteContactoId"));
            plan.AddRange(Attrs("Cliente", 1, "ClienteContactoNombre", "ClienteContactoCargo", "ClienteContactoFono", "ClienteContactoEmail"));
            plan.Add(Rules("Cliente"));
            plan.Add(Create("Producto"));
            plan.AddRange(Attrs("Producto", 0, "ProductoId", "ProductoNombre", "ProductoSku", "ProductoPrecio", "ProductoActivo"));
            plan.Add(Rules("Producto"));
            return plan;
        }

        private static List<ToolCallEntry> Plan3()
        {
            var plan = new List<ToolCallEntry> { Create("Oportunidad") };
            plan.AddRange(Attrs("Oportunidad", 0, "OportunidadId", "OportunidadTitulo", "ClienteId", "ClienteNombre", "VendedorId",
                "VendedorNombre", "OportunidadFecha", "OportunidadEtapa", "OportunidadFechaCierre", "OportunidadUltLinea"));
            plan.Add(Level("Oportunidad", "Linea", "OportunidadLineaId"));
            plan.AddRange(Attrs("Oportunidad", 1, "ProductoId", "ProductoSku", "ProductoNombre", "ProductoPrecio", "ProductoActivo",
                "OportunidadLineaCant", "OportunidadLineaPrecio", "OportunidadLineaImporte"));
            plan.Add(Property("OportunidadLineaImporte", "Attribute", "Formula", "a*b"));
            plan.AddRange(Attrs("Oportunidad", 0, "OportunidadTotal"));
            plan.Add(Property("OportunidadTotal", "Attribute", "Formula", "Sum(a)"));
            plan.Add(Create("Actividad"));
            plan.AddRange(Attrs("Actividad", 0, "ActividadId", "ActividadAsunto", "ActividadTipo"));
            plan.Add(Property("Actividad", "Transaction", "BusinessComponent", "True"));
            plan.Add(Rules("Actividad"));
            plan.Add(Variable("Oportunidad"));
            plan.Add(Rules("Oportunidad"));
            return plan;
        }

        [Test]
        public void Plan2_UnGuardadoPorTransaccion() => Assert.That(Saves(Plan2()), Is.EqualTo(3));

        // Oportunidad: estructura hasta la primera fórmula, el total, la variable y las reglas. Actividad: uno.
        [Test]
        public void Plan3_LasFormulasCortanYElRestoSeAgrupa() => Assert.That(Saves(Plan3()), Is.EqualTo(5));

        [Test]
        public void BusinessComponent_SoloEntraSiEsDeLaMismaTransaccionYBooleano()
        {
            ToolCallEntry[] With(ToolCallEntry next) => new[] { Create("Uno"), next };
            Assert.That(TransactionBatch.Length(With(Property("uno", "Transaction", "BusinessComponent", "True")), 0), Is.EqualTo(2));
            Assert.That(TransactionBatch.Length(With(Property("Dos", "Transaction", "BusinessComponent", "True")), 0), Is.EqualTo(1));
            Assert.That(TransactionBatch.Length(With(Property("Uno", "Transaction", "BusinessComponent", "quizá")), 0), Is.EqualTo(1));
            Assert.That(TransactionBatch.Length(With(Property("Uno", "Transaction", "Description", "True")), 0), Is.EqualTo(1));
        }

        [Test]
        public void Nivel_ConClaveRepetidaOEnOtraTransaccion_CortaElLote()
        {
            var repetida = Attrs("Uno", 0, "A").Concat(new[] { Level("Uno", "L", "A") }).ToList();
            Assert.That(TransactionBatch.Length(repetida, 0), Is.EqualTo(1));
            Assert.That(TransactionBatch.Length(new[] { Create("Uno"), Level("Dos", "L", "K") }, 0), Is.EqualTo(1));
        }
    }
}
