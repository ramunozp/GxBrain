using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Registry;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Qué planes van directo y cuáles necesitan diff.</summary>
    [TestFixture]
    public class RequestCreationRulesTests
    {
        private static ToolCallEntry A(string tool, params (string k, object v)[] pars)
        {
            var d = new Dictionary<string, object>();
            foreach (var p in pars) d[p.k] = p.v;
            return new ToolCallEntry { Tool = tool, Parameters = d };
        }

        private static List<ToolCallEntry> Plan(params ToolCallEntry[] actions) => new List<ToolCallEntry>(actions);

        private static ToolCallEntry Create(string type, string name)
            => A("create_object", ("objectName", name), ("objectType", type));

        private static ToolCallEntry AddAttribute(string trn, string attribute)
            => A("add_transaction_attribute", ("objectName", trn), ("objectType", "Transaction"), ("attributeName", attribute));

        private static bool RequiresDiff(List<ToolCallEntry> plan, params string[] created)
            => RequestCreationRules.RequiresDiff(plan, created);

        [Test]
        public void GrupoDeSubtiposNuevo_VaDirecto()
        {
            var plan = Plan(
                A("create_subtype_group", ("groupName", "Vendedor"), ("subtypes", "VendedorId:PersonaId")),
                A("add_subtype", ("groupName", "Vendedor"), ("subtypeName", "VendedorNombre"), ("supertype", "PersonaNombre")));
            Assert.That(RequiresDiff(plan), Is.False);
        }

        [Test]
        public void ObjetoCreadoEnElPedido_VaDirecto()
        {
            var plan = Plan(AddAttribute("Cliente", "ClienteEmail"),
                A("add_rule", ("objectName", "Cliente"), ("rule", "Noaccept(ClienteEmail);")));
            Assert.That(RequiresDiff(plan, RequestCreationRules.KeyOf("Transaction", "Cliente")), Is.False);
        }

        [Test]
        public void ObjetoExistente_RequiereDiff()
        {
            Assert.That(RequiresDiff(Plan(AddAttribute("Cliente", "ClienteEmail"))), Is.True);
        }

        [Test]
        public void NuevoMasExistente_RequiereDiff()
        {
            var plan = Plan(Create("Transaction", "Contacto"), AddAttribute("Cliente", "ClienteEmail"));
            Assert.That(RequiresDiff(plan), Is.True);
        }

        [Test]
        public void MismoNombreDeOtroTipo_RequiereDiff()
        {
            var plan = Plan(A("set_part_content", ("objectName", "Cliente"), ("objectType", "Procedure")));
            Assert.That(RequiresDiff(plan, RequestCreationRules.KeyOf("Transaction", "Cliente")), Is.True);
        }

        [Test]
        public void ClaveYAtributosDeTransaccionNueva_SonNuevos()
        {
            var plan = Plan(Create("Transaction", "Contacto"), AddAttribute("Contacto", "ContactoEmail"),
                A("set_object_property", ("objectName", "ContactoId"), ("objectType", "Attribute")),
                A("set_object_property", ("objectName", "ContactoEmail"), ("objectType", "Attribute")));
            Assert.That(RequiresDiff(plan), Is.False);
        }

        [Test]
        public void Registro_SoloGuardaAtributosCreados_YSeVacia()
        {
            var registry = new CreatedObjectsRegistry();
            registry.Record(
                Plan(Create("Transaction", "Contacto"), AddAttribute("Contacto", "ContactoEmail"), AddAttribute("Contacto", "PaisId")),
                new List<object> { null, new { attributeCreated = true }, new { attributeCreated = false } });

            Assert.That(registry.RequiresDiff(Plan(A("set_object_property", ("objectName", "ContactoEmail"), ("objectType", "Attribute")))), Is.False);
            Assert.That(registry.RequiresDiff(Plan(A("set_object_property", ("objectName", "PaisId"), ("objectType", "Attribute")))), Is.True);

            registry.Clear();
            Assert.That(registry.RequiresDiff(Plan(AddAttribute("Contacto", "ContactoFono"))), Is.True);
        }

        private static ToolCallEntry SetAttribute(string name)
            => A("set_object_property", ("objectName", name), ("objectType", "Attribute"));

        [Test]
        public void SubtiposNuevosDelPlan_NoAbrenDiff()
        {
            var plan = Plan(
                A("create_subtype_group", ("groupName", "Vendedor"), ("subtypes", "VendedorId:PersonaId, VendedorNombre:PersonaNombre")),
                SetAttribute("VendedorNombre"));
            Assert.That(RequiresDiff(plan), Is.False);
        }

        [Test]
        public void SubtipoAgregadoConAddSubtype_NoAbreDiff_EnElPlan()
        {
            // El grupo se crea en el mismo plan: agregarle un subtipo no es modificar algo que ya existía.
            var plan = Plan(
                A("create_subtype_group", ("groupName", "Vendedor"), ("subtypes", "VendedorId:PersonaId")),
                A("add_subtype", ("groupName", "Vendedor"), ("subtypeName", "VendedorEmail"), ("supertype", "PersonaEmail")),
                SetAttribute("VendedorEmail"));
            Assert.That(RequiresDiff(plan), Is.False);

            // Un grupo que ya existía sí pide diff por el grupo mismo, aunque el subtipo sea nuevo.
            Assert.That(RequiresDiff(Plan(
                A("add_subtype", ("groupName", "Vendedor"), ("subtypeName", "VendedorEmail"), ("supertype", "PersonaEmail")),
                SetAttribute("VendedorEmail"))), Is.True);
        }

        [Test]
        public void Registro_SubtiposCreadosPorGrupoYAddSubtype_NoAbrenDiff()
        {
            var registry = new CreatedObjectsRegistry();
            registry.Record(
                Plan(A("create_subtype_group", ("groupName", "Vendedor"), ("subtypes", "VendedorId:PersonaId, VendedorNombre:PersonaNombre")),
                     A("add_subtype", ("groupName", "Vendedor"), ("subtypeName", "VendedorEmail"), ("supertype", "PersonaEmail"))),
                new List<object> { new { groupName = "Vendedor" }, new { groupName = "Vendedor", subtypeName = "VendedorEmail" } });

            Assert.That(registry.RequiresDiff(Plan(SetAttribute("VendedorId"))), Is.False);
            Assert.That(registry.RequiresDiff(Plan(SetAttribute("VendedorNombre"))), Is.False);
            Assert.That(registry.RequiresDiff(Plan(SetAttribute("VendedorEmail"))), Is.False);
            Assert.That(registry.RequiresDiff(Plan(SetAttribute("PersonaNombre"))), Is.True,
                "un subtipo que ya existía antes del pedido sí pide diff");
        }

        [Test]
        public void Registro_RestauradosYObjetosDeDesignYDataStore_NoAbrenDiff()
        {
            var registry = new CreatedObjectsRegistry();
            registry.Record(
                Plan(A("restore_object", ("objectName", "Cliente"), ("objectType", "Transaction")),
                     A("create_datastore", ("name", "DS_Ventas")),
                     A("create_design", ("name", "DSO_Ventas")),
                     A("create_home", ("homeName", "Inicio_Ventas")),
                     A("create_design", ("name", "DSO_Existente"))),
                new List<object>
                {
                    new { restored = true },
                    new { created = true },
                    new { updated = false },
                    new { created = true },
                    new { updated = true }
                });

            Assert.That(registry.RequiresDiff(Plan(A("set_object_property", ("objectName", "Cliente"), ("objectType", "Transaction")))), Is.False);
            Assert.That(registry.RequiresDiff(Plan(A("set_object_property", ("objectName", "DS_Ventas"), ("objectType", "DataStore")))), Is.False);
            Assert.That(registry.RequiresDiff(Plan(A("set_object_property", ("objectName", "DSO_Ventas"), ("objectType", "DesignSystem")))), Is.False);
            Assert.That(registry.RequiresDiff(Plan(A("set_object_property", ("objectName", "Inicio_Ventas"), ("objectType", "WebPanel")))), Is.False);
            Assert.That(registry.RequiresDiff(Plan(A("set_object_property", ("objectName", "DSO_Existente"), ("objectType", "DesignSystem")))), Is.True,
                "un DSO que la tool informó como actualizado (existía) sí pide diff");
        }

        // Tools de escritura que crean un objeto o atributo y su tratamiento: registradas en el pedido, o sin
        // registro porque su resultado no dice qué creó (motivo escrito aquí).
        private static readonly string[] CreadorasRegistradas =
        {
            "create_object", "create_subtype_group", "add_subtype", "add_transaction_attribute",
            "add_transaction_level", "restore_object", "create_datastore", "create_design", "create_home"
        };

        private static readonly string[] CreadorasSinRegistro =
        {
            "create_masterpage",
            "import_template",
            "import_xpz"
        };

        [Test]
        public void ToolsCreadoras_TodasRegistradasOConMotivoDocumentado()
        {
            if (!GxTestEnvironment.IsAvailable)
                Assert.Inconclusive("GeneXus no disponible: no se puede leer el ToolRegistry.");

            var escritura = new ToolRegistry().GetAll()
                .Where(t => !t.IsReadOnly)
                .Select(t => t.Name)
                .ToList();
            var creadoras = escritura.Where(n => n.StartsWith("create_", StringComparison.Ordinal)
                || n.StartsWith("import_", StringComparison.Ordinal)
                || n == "add_subtype" || n == "add_transaction_attribute"
                || n == "add_transaction_level" || n == "restore_object").ToList();

            var sinClasificar = creadoras.Where(n => !CreadorasRegistradas.Contains(n) && !CreadorasSinRegistro.Contains(n)).ToList();
            Assert.That(sinClasificar, Is.Empty, "Tools creadoras sin registrar en CreatedObjectsRegistry: " + string.Join(", ", sinClasificar));

            // restore_object solo se registra con IRecycleBinRepository (ver ToolRegistry); este test no lo pasa.
            var opcionales = new[] { "restore_object" };
            var faltan = CreadorasRegistradas.Where(n => !escritura.Contains(n) && !opcionales.Contains(n)).ToList();
            Assert.That(faltan, Is.Empty, "Tools registradas que ya no existen en el ToolRegistry: " + string.Join(", ", faltan));
        }
    }
}
