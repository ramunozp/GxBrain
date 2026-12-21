using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxBrain.Sentinel.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    // Lógica pura (sin SDK): filtro de falsos errores por variables no copiadas + guardas de la tool interna.
    [TestFixture]
    public class UncopiedVariableErrorFilterTests
    {
        private const string Source =
            "Do 'X'\n" +                                  // 1
            "&Col.Clear()\n" +                            // 2  (&Col no copiada)
            "&Otra.Clear()\n" +                           // 3  (&Otra sí copiada)
            "&Item.Campo = &Valor\n";                     // 4

        private static ISet<string> Set(params string[] n) =>
            new HashSet<string>(n, System.StringComparer.OrdinalIgnoreCase);

        private static IDictionary<string, string> Src() =>
            new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase) { { "Source", Source } };

        [Test]
        public void OmiteErroresDeLaLineaQueUsaLaVariableNoCopiada()
        {
            var err = "PLAN RECHAZADO\nDETALLE:\n" +
                      "src0294: Unknown function 'Clear' (Procedure 'GxBTmp_P' Source, Line: 2, Char: 6)\n" +
                      "src0216: 'Campo' invalid property. (Procedure 'GxBTmp_P' Source, Line: 4, Char: 7)";
            var omitted = new List<string>();
            var r = UncopiedVariableErrorFilter.Filter(err, Set("Col", "Item"), Src(), omitted);
            Assert.That(r, Is.Null);
            Assert.That(omitted.Count, Is.EqualTo(2));
        }

        [Test]
        public void ConservaErroresDeOtrasLineas()
        {
            var err = "DETALLE:\n" +
                      "src0294: Unknown function 'Clear' (Procedure 'GxBTmp_P' Source, Line: 2, Char: 6)\n" +
                      "src0294: Unknown function 'Clear' (Procedure 'GxBTmp_P' Source, Line: 3, Char: 7)";
            var r = UncopiedVariableErrorFilter.Filter(err, Set("Col"), Src(), new List<string>());
            Assert.That(r, Does.Contain("Line: 3"));
            Assert.That(r, Does.Not.Contain("Line: 2,"));
        }

        [Test]
        public void OmiteLineaQueMencionaLaVariableExplicitamente()
        {
            var err = "src0001: Variable '&Col' undefined";
            Assert.That(UncopiedVariableErrorFilter.Filter(err, Set("col"), null, null), Is.Null);
        }

        [Test]
        public void NoOmiteCodigosNoAcotadosPorLineaDeCodigo()
        {
            // src0100 no está en la lista acotada: aunque la línea de código use &Col, se conserva.
            var err = "src0100: otra cosa (Procedure 'GxBTmp_P' Source, Line: 2, Char: 1)";
            Assert.That(UncopiedVariableErrorFilter.Filter(err, Set("Col"), Src(), null), Is.EqualTo(err));
        }

        [Test]
        public void SinVariablesNoCopiadasNoCambiaNada()
        {
            var err = "src0294: Unknown function 'Clear' (Procedure 'P' Source, Line: 2, Char: 6)";
            Assert.That(UncopiedVariableErrorFilter.Filter(err, Set(), Src(), null), Is.EqualTo(err));
        }

        [Test]
        public void NoConfundePrefijosDeNombre()
        {
            Assert.That(UncopiedVariableErrorFilter.ReferencesVariable("&ColExtra.Clear()", "Col"), Is.False);
            Assert.That(UncopiedVariableErrorFilter.ReferencesVariable("&col.Clear()", "Col"), Is.True);
        }

        [Test]
        public void LineaFueraDeRangoSeConserva()
        {
            var err = "src0294: x (Procedure 'P' Source, Line: 99, Char: 1)";
            Assert.That(UncopiedVariableErrorFilter.Filter(err, Set("Col"), Src(), null), Is.EqualTo(err));
        }

        [TestCase("GxBTmp_Proc", true)]
        [TestCase("GxBTmp_", false)]
        [TestCase("PRCReal", false)]
        [TestCase("gxbtmp_Proc", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void SoloDestinosTemporales(string name, bool expected)
        {
            Assert.That(TempObjectNameGuard.IsTempName(name), Is.EqualTo(expected));
        }

        [Test]
        public void CopyVariablesEsToolInterna()
        {
            Assert.That(InternalToolNames.IsInternal("copy_variables"), Is.True);
            Assert.That(InternalToolNames.IsInternal("add_variable"), Is.False);
        }
    }
}
