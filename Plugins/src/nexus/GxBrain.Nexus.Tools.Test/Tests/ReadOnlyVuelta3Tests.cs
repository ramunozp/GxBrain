using System.Linq;
using GxBrain.Core.Guided;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin.ReadOnlyGuide;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static GxBrain.Nexus.Tools.Test.Tests.GuidedPlanFixture;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Solo lectura, revisión del coordinador (vuelta 3): comparación exacta, validación con encabezado de revisión y ciclos.</summary>
    [TestFixture]
    public class ReadOnlyVuelta3Tests
    {
        // Comprobación de lectura de un atributo de Transaction (nivel dado).
        private static GuidedCheck CheckAtributo(string nombre, string nivel = null, string tipo = null, int? largo = null) => new GuidedCheck
        {
            Kind = "attribute_in_transaction", ObjectType = "Transaction", ObjectName = "Cliente", Target = nombre, Detail = nivel,
            ExpectedType = tipo, ExpectedLength = largo, UserText = "Atributo " + nombre
        };

        // ---- Punto 2: encabezado de la validación con solo lectura ----

        [Test]
        public void Validacion_SoloLectura_EncabezadoDeRevision()
        {
            var texto = PlanExplanationText.Header(false, new[] { "Cliente" }, "Transaction", readOnlyReview: true);
            Assert.That(texto, Does.StartWith("Plan revisado leyendo la KB; GeneXus todavía no lo compiló"));
            Assert.That(texto, Does.Contain("Cliente"));
            Assert.That(texto, Does.Not.Contain("por validar"));
        }

        // ---- Punto 3: comparación exacta con la forma real de cada tool ----

        [Test]
        public void Atributo_ClienteId_NoSeDaPorPresenteConActividadClienteId()
        {
            var data = JObject.FromObject(new { attributes = new[] { new { name = "ActividadClienteId", type = "VARCHAR", length = 8 } } });
            Assert.That(GuidedReadRules.Missing(CheckAtributo("ClienteId"), data), Is.Not.Null);
        }

        [Test]
        public void Atributo_MismoNombreSinImportarMayusculas_CumpleYNivelSeLee()
        {
            var data = JObject.FromObject(new { attributes = new[] { new { name = "clienteid", type = "NUMERIC", length = 8 } } });
            Assert.That(GuidedReadRules.Missing(CheckAtributo("ClienteId"), data), Is.Null);
            var req = GuidedReadRules.RequestFor(CheckAtributo("ClienteId", nivel: "1"));
            Assert.That(req.Args["levelIndex"], Is.EqualTo(1));
        }

        [Test]
        public void Atributo_LargoDistinto_FaltaSiElPlanLoPide()
        {
            var data = JObject.FromObject(new { attributes = new[] { new { name = "Nombre", type = "VARCHAR", length = 20 } } });
            Assert.That(GuidedReadRules.Missing(CheckAtributo("Nombre", tipo: "VarChar", largo: 30), data), Is.Not.Null);
            Assert.That(GuidedReadRules.Missing(CheckAtributo("Nombre", tipo: "VarChar", largo: 20), data), Is.Null);
        }

        [Test]
        public void Nivel_ComparaElNombreExacto()
        {
            var check = new GuidedCheck { Kind = "level_in_transaction", ObjectName = "Cliente", Target = "Contacto", UserText = "Nivel" };
            Assert.That(GuidedReadRules.Missing(check, JObject.FromObject(new { levels = new[] { new { levelName = "ContactoX" } } })), Is.Not.Null);
            Assert.That(GuidedReadRules.Missing(check, JObject.FromObject(new { levels = new[] { new { levelName = "Contacto" } } })), Is.Null);
        }

        [Test]
        public void Variable_TotalNoSeDaPorPresenteConSubTotal()
        {
            var check = new GuidedCheck { Kind = "variable_exists", ObjectName = "P", Target = "Total", UserText = "Variable" };
            Assert.That(GuidedReadRules.Missing(check, JObject.FromObject(new { variables = new[] { new { name = "SubTotal" } } })), Is.Not.Null);
            Assert.That(GuidedReadRules.Missing(check, JObject.FromObject(new { variables = new[] { new { name = "Total" } } })), Is.Null);
        }

        [Test]
        public void Propiedad_CompruebaElValorDeESaPropiedad()
        {
            var check = new GuidedCheck { Kind = "property_value", ObjectName = "Cliente", Detail = "ContextualTitle", Expected = "Nombre", UserText = "Prop" };
            var otra = JObject.FromObject(new { allProperties = new[] { new { name = "ContextualTitle", value = "Código" }, new { name = "Otra", value = "Nombre" } } });
            Assert.That(GuidedReadRules.Missing(check, otra), Is.Not.Null);
            var bien = JObject.FromObject(new { allProperties = new[] { new { name = "ContextualTitle", value = "Nombre" } } });
            Assert.That(GuidedReadRules.Missing(check, bien), Is.Null);
            var booleana = new GuidedCheck { Kind = "property_value", ObjectName = "P", Detail = "isMain", Expected = "true", UserText = "Prop" };
            Assert.That(GuidedReadRules.Missing(booleana, JObject.FromObject(new { allProperties = new[] { new { name = "isMain", value = "False" } } })), Is.Not.Null);
        }

        [Test]
        public void Evento_CabeceraExacta_NoPrefijo()
        {
            var source = "Event 'Cerrar'\n    &x = 1\nEndEvent\n";
            var check = new GuidedCheck { Kind = "event_present", ObjectName = "P", Target = "Cerrar", UserText = "Evento" };
            Assert.That(GuidedReadRules.Missing(check, JObject.FromObject(new { events = source })), Is.Null);
            check.Target = "Cerr";
            Assert.That(GuidedReadRules.Missing(check, JObject.FromObject(new { events = source })), Is.Not.Null);
        }

        [Test]
        public void Indice_ColumnasEnOrden()
        {
            var check = new GuidedCheck { Kind = "index_exists", ObjectName = "T", Target = "UProducto", Expected = "ProductoCodigo", UserText = "Índice" };
            var data = JObject.FromObject(new { indexes = new[] { new { name = "UProducto", members = new[] { "ProductoCodigo" } } } });
            Assert.That(GuidedReadRules.Missing(check, data), Is.Null);
            check.Expected = "ProductoCodigo, ProductoNombre";
            Assert.That(GuidedReadRules.Missing(check, data), Is.Not.Null);
        }

        [Test]
        public void Subtipo_ComparaSupertipo()
        {
            var check = new GuidedCheck { Kind = "subtype_in_group", ObjectName = "G", Target = "ActividadClienteId", Expected = "ClienteId", UserText = "Sub" };
            var data = JObject.FromObject(new { subtypes = new[] { new { name = "ActividadClienteId", supertype = "ClienteId" } } });
            Assert.That(GuidedReadRules.Missing(check, data), Is.Null);
            check.Expected = "VendedorId";
            Assert.That(GuidedReadRules.Missing(check, data), Is.Not.Null);
        }

        // ---- Punto 5: dependencia circular procedimiento ↔ transacción ----

        [Test]
        public void Ciclo_TransaccionLlamaAProcedimientoQueLaUsa_SeDejaParaElFinal()
        {
            var plan = Acciones(
                A("create_object", ("objectName", "X"), ("objectType", "Transaction")),
                A("create_object", ("objectName", "P"), ("objectType", "Procedure")),
                A("set_part_content", ("objectName", "X"), ("objectType", "Transaction"), ("partName", "RulesPart"), ("content", "P.Call(1);")),
                A("set_part_content", ("objectName", "P"), ("objectType", "Procedure"), ("partName", "Source"), ("content", "For Each X\n    &y = 1\nEndFor"))
            );
            var ciclos = GuidedCycles.Find(plan);
            Assert.That(ciclos.Count, Is.EqualTo(1));
            Assert.That(ciclos[0].Owner, Is.EqualTo("X"));
            Assert.That(ciclos[0].Callee, Is.EqualTo("P"));

            var guia = GuidedStepsBuilder.Build(plan, "es");
            Assert.That(guia, Does.Contain(GuidedTexts.CycleTitle("es")));
            // La regla que llama a P no se pega en el paso de X: aparece solo después del paso final.
            int paso = guia.IndexOf(GuidedTexts.CycleTitle("es"));
            Assert.That(guia.Substring(0, paso), Does.Not.Contain("P.Call(1);"));
            Assert.That(guia.Substring(paso), Does.Contain("P.Call(1);"));
        }

        [Test]
        public void SinCiclo_NoHayAccionesDiferidas()
        {
            var plan = Acciones(
                A("create_object", ("objectName", "X"), ("objectType", "Transaction")),
                A("create_object", ("objectName", "P"), ("objectType", "Procedure")),
                A("set_part_content", ("objectName", "X"), ("objectType", "Transaction"), ("partName", "RulesPart"), ("content", "P.Call(1);")),
                A("set_part_content", ("objectName", "P"), ("objectType", "Procedure"), ("partName", "Source"), ("content", "&y = 1"))
            );
            Assert.That(GuidedCycles.Find(plan), Is.Empty);
            Assert.That(GuidedStepsBuilder.Build(plan, "es"), Does.Not.Contain(GuidedTexts.CycleTitle("es")));
        }
    }
}
