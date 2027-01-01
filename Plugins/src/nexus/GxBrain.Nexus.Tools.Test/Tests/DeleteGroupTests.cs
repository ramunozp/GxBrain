using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Crud;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class DeleteGroupTests
    {
        private static ToolCallEntry Delete(string name, string type = "Procedure", bool confirm = true)
            => new ToolCallEntry
            {
                Tool = "delete_object",
                Parameters = new Dictionary<string, object>
                {
                    { "objectName", name }, { "objectType", type }, { "confirm", confirm }
                }
            };

        private static KeyValuePair<(string objType, string objName), List<ToolCallEntry>> Group(string name,
            params ToolCallEntry[] actions)
            => new KeyValuePair<(string objType, string objName), List<ToolCallEntry>>(("Procedure", name), actions.ToList());

        [Test]
        public void Length_CuentaBorradosSeguidos()
        {
            var actions = new List<ToolCallEntry> { Delete("A", "Transaction"), Delete("B"), new ToolCallEntry { Tool = "add_rule" } };
            Assert.AreEqual(2, DeleteBatch.Length(actions, 0));
            Assert.AreEqual(1, DeleteBatch.Length(actions, 2));
        }

        [Test]
        public void Length_CortaEnRepetidoSinConfirmarOContenedor()
        {
            Assert.AreEqual(1, DeleteBatch.Length(new List<ToolCallEntry> { Delete("A"), Delete("a") }, 0));
            Assert.AreEqual(1, DeleteBatch.Length(new List<ToolCallEntry> { Delete("A"), Delete("B", confirm: false) }, 0));
            Assert.AreEqual(1, DeleteBatch.Length(new List<ToolCallEntry> { Delete("A"), Delete("M", "Module") }, 0));
        }

        [Test]
        public void MergeGroups_UneLosGruposQueSoloBorranDespuesDeLosCambios()
        {
            var merged = DeleteBatch.MergeGroups(new[]
            {
                Group("A", Delete("A")),
                Group("C", new ToolCallEntry { Tool = "add_rule" }),
                Group("B", Delete("B")),
            });
            Assert.AreEqual(2, merged.Count);
            Assert.AreEqual("C", merged[0].Key.objName);
            Assert.AreEqual("A, B", merged[1].Key.objName);
            Assert.AreEqual(2, merged[1].Value.Count);
        }

        [Test]
        public void Run_CopiaTodoAntesDeBorrarEnUnaSolaOperacion()
        {
            var steps = new List<string>();
            var outcome = GroupDelete.Run(new[] { "A", "B" },
                t => { steps.Add("copia " + t); return true; },
                t => steps.Add("cierra " + t),
                list => steps.Add("borra " + string.Join("+", list)),
                t => false,
                () => steps.Add("cierra borrados"),
                ex => ex.Message);

            CollectionAssert.AreEqual(new[] { "copia A", "copia B", "cierra A", "cierra B", "borra A+B", "cierra borrados" }, steps);
            Assert.IsNull(outcome.Error);
            Assert.AreEqual(2, outcome.Deleted.Count);
        }

        [Test]
        public void Run_BorradoParcial_InformaLoBorradoYLoQueSigue()
        {
            var outcome = GroupDelete.Run(new[] { "A", "B" }, t => true, t => { },
                list => throw new InvalidOperationException("rechazado"),
                t => t == "B", () => { }, ex => ex.Message);

            Assert.AreEqual("rechazado", outcome.Error);
            Assert.AreEqual("A", outcome.Deleted.Single().Target);
            Assert.AreEqual("B", outcome.Remaining.Single());
        }
    }
}
