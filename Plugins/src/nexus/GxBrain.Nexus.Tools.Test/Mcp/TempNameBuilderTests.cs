using System;
using System.Collections.Generic;
using NUnit.Framework;
using GxBrain.Sentinel.Execution;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>Nombres temporales del DryRun: nunca superan el límite de la KB, son únicos y deterministas.</summary>
    [TestFixture]
    public class TempNameBuilderTests
    {
        [Test]
        public void NombreCorto_SoloPrefijo()
        {
            Assert.AreEqual("GxBTmp_Factura", TempNameBuilder.Build("Factura", 30));
        }

        [Test]
        public void Nombre23_CabeJustoSinHash()
        {
            var n = new string('A', 23);
            Assert.AreEqual("GxBTmp_" + n, TempNameBuilder.Build(n, 30));
        }

        [Test]
        public void Nombre25_PRCActualizaEtapaCausaWeb_RespetaLimite()
        {
            var t = TempNameBuilder.Build("PRCActualizaEtapaCausaWeb", 30);
            Assert.AreEqual(30, t.Length);
            StringAssert.StartsWith(TempNameBuilder.Prefix, t);
            StringAssert.StartsWith("GxBTmp_PRCActualizaEt", t.Substring(0, 21));
        }

        [Test]
        public void Nombre30Exactos_RespetaLimite()
        {
            var n = new string('B', 30);
            var t = TempNameBuilder.Build(n, 30);
            Assert.AreEqual(30, t.Length);
            Assert.AreNotEqual("GxBTmp_" + n, t);
        }

        [Test]
        public void Determinista_MismoNombreMismoTemporal_YSinDistinguirMayusculas()
        {
            var n = "PRCActualizaEtapaCausaWeb";
            Assert.AreEqual(TempNameBuilder.Build(n, 30), TempNameBuilder.Build(n, 30));
            Assert.AreEqual(TempNameBuilder.Build(n.ToLowerInvariant(), 30).Substring(24),
                            TempNameBuilder.Build(n.ToUpperInvariant(), 30).Substring(24));
        }

        [Test]
        public void Unicidad_NombresQueSeTruncanIgual_DanTemporalesDistintos()
        {
            var a = TempNameBuilder.Build("AsignacionViajeEntregaCiudadXX1", 30);
            var b = TempNameBuilder.Build("AsignacionViajeEntregaCiudadXX2", 30);
            Assert.AreNotEqual(a, b);
            Assert.LessOrEqual(a.Length, 30);
            Assert.LessOrEqual(b.Length, 30);
        }

        [Test]
        public void Unicidad_MuchosNombres_SinColisiones()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < 5000; i++)
                Assert.IsTrue(seen.Add(TempNameBuilder.Build("ProcedimientoMuyLargoDeNegocio" + i, 30)), "colisión en " + i);
        }

        [TestCase(10)] [TestCase(14)] [TestCase(23)] [TestCase(30)] [TestCase(40)] [TestCase(128)]
        public void LongitudMaxima_NuncaSuperaElLimite(int limit)
        {
            foreach (var len in new[] { 1, 5, 16, 23, 25, 30, 31, 60 })
            {
                var t = TempNameBuilder.Build(new string('Z', len), limit);
                Assert.LessOrEqual(t.Length, Math.Max(limit, TempNameBuilder.Prefix.Length + 1), $"len={len} limit={limit} → {t}");
                StringAssert.StartsWith(TempNameBuilder.Prefix, t);
            }
        }

        [Test]
        public void ReservaDeSufijo_TransactionDejaLugarParaId()
        {
            var t = TempNameBuilder.Build("ComprobanteDeVentaInternaX", 30, reservedSuffix: 2);
            Assert.LessOrEqual(t.Length + 2, 30);
        }

        [Test]
        public void SoloCaracteresValidosDeIdentificador()
        {
            var t = TempNameBuilder.Build("PRCActualizaEtapaCausaWeb", 30);
            StringAssert.IsMatch("^[A-Za-z0-9_]+$", t);
        }
    }
}
