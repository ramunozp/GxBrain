using System.Linq;
using NUnit.Framework;
using GxBrain.Nexus.Tools.Tools.Design;

namespace GxBrain.Nexus.Tools.Test.Design
{
    [TestFixture]
    public class ControlCatalogTests
    {
        [Test]
        public void Catalog_CoversCoreControls()
        {
            var names = ControlCatalog.Controls.Select(c => c.Name).ToList();
            foreach (var expected in new[] { "Table", "Attribute/Variable", "Button/Action", "Grid", "ErrorViewer" })
                Assert.IsTrue(names.Contains(expected), $"falta control {expected}");
        }

        [Test]
        public void EveryControl_HasFormElementAndExample()
        {
            foreach (var c in ControlCatalog.Controls)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(c.FormElement), $"{c.Name} sin FormElement");
                Assert.IsFalse(string.IsNullOrWhiteSpace(c.Example), $"{c.Name} sin Example");
            }
        }

        [Test]
        public void ConfirmedControls_ComeFromRealDump()
        {
            var grid = ControlCatalog.Controls.First(c => c.Name == "Grid");
            Assert.IsTrue(grid.Confirmed, "Grid debe estar confirmado (dump EmpresaWW)");
            Assert.IsTrue(grid.FormElement.Contains("simplegrid"));
        }
    }
}
