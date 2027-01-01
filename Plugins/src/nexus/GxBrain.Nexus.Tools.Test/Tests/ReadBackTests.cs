using Artech.Genexus.Common;
using GxBrain.Nexus.Tools.Tools.Parts;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class ReadBackTests
    {
        [Test]
        public void Diff_SinDiferencias_EsNull()
        {
            var diff = new ReadBackDiff().Add("puerto", 3306, "3306").Add("nombre", "Base", " base ").Note(null);
            Assert.That(diff.Result, Is.Null);
        }

        [Test]
        public void Diff_InformaEsperadoYLeido()
        {
            var diff = new ReadBackDiff().Add("nombre", "Nuevo", "Viejo").Result;
            Assert.That(diff, Does.Contain("Nuevo").And.Contain("Viejo"));
        }

        [Test]
        public void Diff_Secreto_NoMuestraValores()
        {
            var diff = new ReadBackDiff().Add("password", "clave1", "clave2", secret: true).Result;
            Assert.That(diff, Does.Contain("password").And.Not.Contain("clave"));
        }

        [TestCase(true, "Se revirtió")]
        [TestCase(false, "No se pudo revertir")]
        public void Mensaje_IndicaSiSeRevirtio(bool reverted, string expected)
            => Assert.That(ReadBackDiff.FailMessage("el objeto", "x", reverted), Does.Contain(expected));

        [Test]
        public void Texto_ToleraFormatoYAgregados()
            => Assert.That(ReadBackText.Missing("regla", "parm(in:&Id);", "// otra\r\nParm( in:&Id );\r\n"), Is.Null);

        [Test]
        public void Texto_AusenteOIgnorado_SeInforma()
            => Assert.That(ReadBackText.Missing("regla", "error('a');", "noaccept(Id);"), Does.Contain("regla"));

        [Test]
        public void Texto_ModuloAgregadoYEspaciosCambiados_SeTolera()
        {
            Assert.That(ReadBackText.Missing("SourcePart", "For Each Trn\n    &a=TrnId+1\nEndFor",
                "For Each Mod.Trn\r\n\t&a = TrnId + 1\r\nEndFor"), Is.Null);
        }

        [Test]
        public void Texto_CalificadorDeModuloAgregado_SeTolera()
        {
            const string written = "For Each Objeto\n    Where ObjetoId = &pId\nEndFor";
            const string saved = "For Each Modulo.Objeto\n    Where ObjetoId = &pId\nEndFor";
            Assert.That(ReadBackText.Missing("fuente", written, saved), Is.Null);
            Assert.That(ReadBackText.Missing("fuente", "&a = Objeto", "&a = Sub.Modulo.Objeto"), Is.Null);
        }

        [Test]
        public void Texto_CalificadorNoPermitido_SigueSiendoDiferencia()
        {
            // Variable (&), ya calificado con punto, y dentro de un literal: no son módulo agregado.
            Assert.That(ReadBackText.Missing("fuente", "&a = &Objeto", "&a = Modulo.Objeto"), Does.Contain("fuente"));
            Assert.That(ReadBackText.Missing("fuente", "&a.Objeto", "&a.Modulo.Objeto"), Does.Contain("fuente"));
            Assert.That(ReadBackText.Missing("fuente", "Msg('Objeto')", "Msg('Modulo.Objeto')"), Does.Contain("fuente"));
        }

        [TestCase("For Each Objeto", "For Each Modulo.Objetos", "nombre cambiado")]
        [TestCase("A = 1\nB = 2", "A = 1", "línea perdida")]
        [TestCase("&x = 1", "&x = 2", "valor distinto")]
        [TestCase("// nota uno", "// nota dos", "comentario distinto")]
        [TestCase("Msg('Elija')", "Msg('Elija una opcion')", "literal distinto")]
        public void Texto_CambiosReales_SiguenFallando(string written, string saved, string caso)
            => Assert.That(ReadBackText.Missing("fuente", written, saved), Does.Contain("fuente"), caso);

        [Test]
        public void Controles_FaltantesSeListan()
        {
            const string written = "<t controlName=\"Uno\"/><t controlName='Dos'/>";
            Assert.That(ReadBackText.MissingControls(written, "<x controlName=\"Uno\" />"), Does.Contain("Dos"));
            Assert.That(ReadBackText.MissingControls(written, "<x controlName=\"dos\"/><x controlName=\"Uno\"/>"), Is.Null);
            Assert.That(ReadBackText.MissingControls(written, ""), Is.Not.Null);
        }

        private static VariableReadBack Saved() => new VariableReadBack
        {
            Type = eDBType.NUMERIC, Length = 12, Decimals = 2, IsCollection = false,
            BasedOnDomain = "Importe", Description = "Total"
        };

        [Test]
        public void Variable_SoloComparaLoPedido()
        {
            Assert.That(new VariableReadBack().Mismatch(Saved()), Is.Null);
            Assert.That(new VariableReadBack { Type = eDBType.NUMERIC, Length = 12, BasedOnDomain = "importe" }
                .Mismatch(Saved()), Is.Null);
        }

        [Test]
        public void Variable_DiferenciasDeTipoLargoYBase()
        {
            var diff = new VariableReadBack
            {
                Type = eDBType.NUMERIC, Length = 8, Decimals = 0, BasedOnAttribute = "Precio", IsCollection = true
            }.Mismatch(Saved());
            Assert.That(diff, Does.Contain("largo").And.Contain("decimales").And.Contain("atributo base")
                .And.Contain("colección"));
        }

        [Test]
        public void Variable_Inexistente_SeInforma()
            => Assert.That(new VariableReadBack().Mismatch(null), Is.Not.Null);
    }
}
