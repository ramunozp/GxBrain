using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Elección del módulo/carpeta u objeto a mostrar en el KB Explorer.</summary>
    [TestFixture]
    public class RevealTargetSelectorTests
    {
        private static ToolCallEntry A(string tool, params (string k, object v)[] pars)
        {
            var d = new Dictionary<string, object>();
            foreach (var p in pars) d[p.k] = p.v;
            return new ToolCallEntry { Tool = tool, Parameters = d };
        }

        private static ToolCallEntry Create(string type, string name)
            => A("create_object", ("objectType", type), ("objectName", name));

        private static ToolCallEntry Move(string name, string folder)
            => A("move_object_to_folder", ("objectName", name), ("targetFolder", folder));

        private static RevealTarget Select(params ToolCallEntry[] actions) => RevealTargetSelector.Select(actions);

        [Test]
        public void CreadosConModulo_ExpandeElDestino()
        {
            var t = Select(Create("Module", "Base"),
                A("create_object", ("objectType", "Procedure"), ("objectName", "P1"), ("module", "Base.Hijo")),
                A("create_subtype_group", ("groupName", "G"), ("module", "Base.Hijo")),
                A("create_object", ("objectType", "Procedure"), ("objectName", "P2"), ("folder", "Otra")));
            Assert.That(t.Name, Is.EqualTo("Hijo"));
            Assert.That(t.IsContainer, Is.True);
        }

        [Test]
        public void DestinoDeMovimiento_MasUsado()
        {
            var t = Select(Create("Procedure", "P1"), Create("Procedure", "P2"), Create("Procedure", "P3"),
                Move("P1", "Otra"), Move("P2", "Destino"), Move("P3", "Destino"));
            Assert.That(t.Name, Is.EqualTo("Destino"));
            Assert.That(t.IsContainer, Is.True);
        }

        [Test]
        public void DestinoDeObjetosCreados_PesaMasQueOtrosMovimientos()
        {
            var t = Select(Move("Viejo1", "Archivo"), Move("Viejo2", "Archivo"),
                Create("Procedure", "P1"), Move("P1", "Destino"));
            Assert.That(t.Name, Is.EqualTo("Destino"));
        }

        [Test]
        public void SinMovimientos_ModuloCreado()
        {
            var t = Select(Create("Transaction", "T1"), Create("Folder", "F1"), Create("Module", "M1"));
            Assert.That(t.Name, Is.EqualTo("M1"));
            Assert.That(t.IsContainer, Is.True);
        }

        [Test]
        public void SinContenedor_PrimerObjetoCreado()
        {
            var t = Select(Create("Transaction", "T1"), Create("Procedure", "P1"));
            Assert.That(t.Name, Is.EqualTo("T1"));
            Assert.That(t.ObjectType, Is.EqualTo("Transaction"));
            Assert.That(t.IsContainer, Is.False);
        }

        [Test]
        public void BorradoYRenombrado()
        {
            var t = Select(Create("Procedure", "P1"), Create("Procedure", "P2"),
                A("delete_object", ("objectName", "P1"), ("objectType", "Procedure")),
                A("rename_object", ("objectName", "P2"), ("objectType", "Procedure"), ("newObjectName", "P9")));
            Assert.That(t.Name, Is.EqualTo("P9"));
        }

        private static ToolCallEntry CreateIn(string type, string name, string module)
            => A("create_object", ("objectType", type), ("objectName", name), ("module", module));

        [Test]
        public void Contenedor_IndicaElUltimoObjetoCreadoDentro()
        {
            var t = Select(Create("Module", "M"), CreateIn("Transaction", "T1", "M"), CreateIn("Transaction", "T2", "M"),
                A("add_transaction_attribute", ("objectName", "T2"), ("attributeName", "X")));
            Assert.That(t.Name, Is.EqualTo("M"));
            Assert.That(t.ChildName, Is.EqualTo("T2"));
            Assert.That(t.ChildType, Is.EqualTo("Transaction"));
        }

        [Test]
        public void UnaSolaCreacionConModulo_ExpandeElPadre()
        {
            var t = Select(CreateIn("Procedure", "P1", "M.Sub"));
            Assert.That(t.Name, Is.EqualTo("Sub"));
            Assert.That(t.ChildName, Is.EqualTo("P1"));
            Assert.That(t.IsContainer, Is.True);
        }

        [Test]
        public void MovimientoSolo_IndicaElObjetoMovido()
        {
            var t = Select(Move("P1", "Destino"));
            Assert.That(t.Name, Is.EqualTo("Destino"));
            Assert.That(t.ChildName, Is.EqualTo("P1"));
        }

        [Test]
        public void ModuloVacio_SinHijo()
        {
            var t = Select(Create("Module", "M"));
            Assert.That(t.Name, Is.EqualTo("M"));
            Assert.That(t.ChildName, Is.Null);
        }

        [Test]
        public void SoloModificaciones_NoMuestraNada()
        {
            Assert.That(Select(A("add_rule", ("objectName", "T1"))), Is.Null);
            Assert.That(RevealTargetSelector.Select(null), Is.Null);
        }
    }
}
