using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Creación directa en módulo/carpeta: plegado create+move, destinos, rutas y orden de fases.</summary>
    [TestFixture]
    public class CreateInModuleTests
    {
        private static ToolCallEntry A(string tool, params (string k, object v)[] pars)
        {
            var d = new Dictionary<string, object>();
            foreach (var p in pars) d[p.k] = p.v;
            return new ToolCallEntry { Tool = tool, Parameters = d };
        }

        private static ToolCallEntry Create(string type, string name, string module = null)
            => module == null
                ? A("create_object", ("objectType", type), ("objectName", name))
                : A("create_object", ("objectType", type), ("objectName", name), ("module", module));

        private static ToolCallEntry Move(string name, string target, string type = null)
            => type == null
                ? A("move_object_to_folder", ("objectName", name), ("targetFolder", target))
                : A("move_object_to_folder", ("objectName", name), ("targetFolder", target), ("objectType", type));

        private static ToolCallEntry Attr(string trn, string name)
            => A("add_transaction_attribute", ("objectName", trn), ("objectType", "Transaction"), ("attributeName", name));

        [Test]
        public void Plegado_CreateYMove_QuedaUnaSolaCreacionConDestino()
        {
            var plan = new[] { Create("Transaction", "Uno"), Move("Uno", "Destino", "Transaction"), Attr("Uno", "UnoA") };

            var r = CreateMoveFolding.Fold(plan);

            Assert.That(r.Actions.Select(a => a.Tool), Is.EqualTo(new[] { "create_object", "add_transaction_attribute" }));
            Assert.That(r.Actions[0].Parameters["targetFolder"], Is.EqualTo("Destino"));
            Assert.That(r.Folded.Single().Index, Is.EqualTo(1));
            Assert.That(plan[0].Parameters.ContainsKey("targetFolder"), Is.False, "no modifica el plan original");
            Assert.That(TransactionBatch.Length(r.Actions, 0), Is.EqualTo(2), "atributos con el mismo guardado");
        }

        [Test]
        public void Plegado_DestinoCreadoAntes_SePliega()
        {
            var r = CreateMoveFolding.Fold(new[] { Create("Module", "Destino"), Create("Procedure", "P"), Move("P", "Destino") });

            Assert.That(r.Actions.Count, Is.EqualTo(2));
        }

        [Test]
        public void Plegado_NoAplica()
        {
            // Destino creado entre medio, objeto que ya existía, destino propio y temporal.
            var casos = new[]
            {
                new[] { Create("Procedure", "P"), Create("Module", "Destino"), Move("P", "Destino") },
                new[] { Move("Viejo", "Destino") },
                new[] { Create("Procedure", "P", "Otro"), Move("P", "Destino") },
                new[] { A("create_object", ("objectName", "P"), ("objectType", "Procedure"), ("temporary", true)), Move("P", "Destino") },
                new[] { Create("Procedure", "P"), Move("P", "Destino", "Transaction") }
            };
            foreach (var plan in casos)
                Assert.That(CreateMoveFolding.Fold(plan).Folded, Is.Empty);
        }

        [Test]
        public void Plegado_SoloElPrimerMovimiento()
        {
            var r = CreateMoveFolding.Fold(new[] { Create("Procedure", "P"), Move("P", "A"), Move("P", "B") });

            Assert.That(r.Actions.Count, Is.EqualTo(2));
            Assert.That(r.Actions[0].Parameters["targetFolder"], Is.EqualTo("A"));
            Assert.That(r.Actions[1].Parameters["targetFolder"], Is.EqualTo("B"));
        }

        [Test]
        public void Destinos_SoloLosQueDebenExistirEnLaKb()
        {
            var plan = new List<ToolCallEntry>
            {
                Create("Module", "Nuevo"),
                Create("Procedure", "P1", "Nuevo"),
                Create("Procedure", "P2", "Previo.Sub"),
                Create("Procedure", "P3", "Tarde"),
                Create("Module", "Tarde"),
                Move("Viejo", "Despues"),
                Create("Folder", "Despues")
            };

            Assert.That(ContainerPath.DestinationsToCheck(plan), Is.EqualTo(new[] { "Previo", "Sub", "Tarde" }));
        }

        [Test]
        public void Rutas_ResuelveYDetectaAmbiguedad()
        {
            ContainerCandidate<int> C(int id, string name, bool module, params string[] ancestors)
                => new ContainerCandidate<int>(id, name, module, ancestors);
            var all = new[] { C(1, "Crm", true), C(2, "Sub", true, "Crm"), C(3, "Sub", true, "Ventas"), C(4, "Crm", false, "Ventas") };

            Assert.That(ContainerPath.Find("crm", all).Single().Item, Is.EqualTo(1));
            Assert.That(ContainerPath.Find("Crm.Sub", all).Single().Item, Is.EqualTo(2));
            Assert.That(ContainerPath.Find("Sub", all).Count, Is.EqualTo(2));
            Assert.That(ContainerPath.Find("Sub", all, "Ventas").Single().Item, Is.EqualTo(3));
            Assert.That(ContainerPath.Find("Nada", all), Is.Empty);
        }

        [Test]
        public void Fases_ElModuloVaPrimero()
        {
            var groups = new List<(string, string, List<ToolCallEntry>)>
            {
                ("Procedure", "Suelto", new List<ToolCallEntry> { Create("Procedure", "Suelto") }),
                ("Procedure", "P", new List<ToolCallEntry> { Create("Procedure", "P", "Base.Hijo") }),
                ("Module", "Hijo", new List<ToolCallEntry> { Create("Module", "Hijo", "Base") }),
                ("Module", "Base", new List<ToolCallEntry> { Create("Module", "Base") })
            };

            var phases = PhasePlanner.Build(groups);

            Assert.That(phases.Single().Objects.Select(o => o.Name), Is.EqualTo(new[] { "Base", "Hijo", "Suelto", "P" }));
        }
    }
}
