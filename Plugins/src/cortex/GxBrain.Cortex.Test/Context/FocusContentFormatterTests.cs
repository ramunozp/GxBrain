using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class FocusContentFormatterTests
    {
        [Test]
        public void Format_RenderizaIdentidad_Referencias_Estructura_YParts()
        {
            var content = new FocusObjectContent(
                "Factura", "Transaction", "Ventas",
                new[]
                {
                    new FocusLevel("Factura", "Factura", new[]
                    {
                        new FocusAttribute("FacturaId", "Numeric(4)", true, false),
                        new FocusAttribute("ClienteId", "Numeric(4)", false, true, "Cliente"),
                        new FocusAttribute("FacturaFecha", "Date", false, false)
                    },
                    new[]
                    {
                        new FocusIndex("IFACTURACLIENTE", "Duplicate", new[] { "ClienteId" })
                    }),
                    new FocusLevel("FacturaDet", "FacturaDet", new[]
                    {
                        new FocusAttribute("FacturaId", "Numeric(4)", true, true, "Factura"), // PK heredada + FK al padre
                        new FocusAttribute("FacturaDetId", "Numeric(4)", true, false)
                    })
                },
                new[] { new FocusPart("Rules", "parm(in:&x);") });

            var md = FocusContentFormatter.Format(content,
                new[] { "Cliente" }, new[] { "Home" });

            Assert.That(md, Does.Contain("Objeto en foco: Factura (Transaction) — módulo Ventas"));
            Assert.That(md, Does.Contain("Llama a (sale, 1er nivel): Cliente"));
            Assert.That(md, Does.Contain("Lo llama (entra, 1er nivel): Home"));
            Assert.That(md, Does.Contain("Nivel «Factura» [tabla: Factura]:"));
            Assert.That(md, Does.Contain("FacturaId: Numeric(4) (PK)"));
            Assert.That(md, Does.Contain("ClienteId: Numeric(4) (FK → Cliente)"));
            Assert.That(md, Does.Contain("FacturaFecha: Date"));
            Assert.That(md, Does.Contain("Nivel «FacturaDet» [tabla: FacturaDet]:"));
            Assert.That(md, Does.Contain("FacturaId: Numeric(4) (PK, FK → Factura)")); // PK + FK combinados
            Assert.That(md, Does.Contain("Índices:"));
            Assert.That(md, Does.Contain("· IFACTURACLIENTE (Duplicate): ClienteId"));
            Assert.That(md, Does.Contain("Rules:"));
            Assert.That(md, Does.Contain("parm(in:&x);"));
        }

        [Test]
        public void Format_SinReferencias_MuestraNinguna()
        {
            var content = new FocusObjectContent("Proc1", "Procedure", "Web", null, null);
            var md = FocusContentFormatter.Format(content, null, null);

            Assert.That(md, Does.Contain("Llama a (sale, 1er nivel): (ninguna)"));
            Assert.That(md, Does.Contain("Lo llama (entra, 1er nivel): (ninguna)"));
        }

        [Test]
        public void Format_ContentNull_DevuelveNull()
        {
            Assert.That(FocusContentFormatter.Format(null, null, null), Is.Null);
        }
    }
}
