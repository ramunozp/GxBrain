using System;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Nexus.Tools.Tools.Base;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    // Contrato: toda tool de Tools\Patterns es de solo lectura (evita que una futura tool de escritura
    // de instancias quede abierta a los agentes por error).
    [TestFixture]
    public class PatternToolsContractTests
    {
        [Test]
        public void TodasLasToolsDePatterns_SonIsReadOnly()
        {
            if (!GxTestEnvironment.IsAvailable)
                Assert.Inconclusive("GeneXus no disponible — test omitido.");

            var types = typeof(KbToolBase).Assembly.GetTypes()
                .Where(t => t.Namespace == "GxBrain.Nexus.Tools.Tools.Patterns"
                         && !t.IsAbstract && typeof(IKbTool).IsAssignableFrom(t))
                .ToList();

            Assert.That(types.Count, Is.GreaterThanOrEqualTo(5), "Se esperaban ≥5 tools de patrones.");
            foreach (var t in types)
            {
                var tool = (IKbTool)Activator.CreateInstance(t);
                Assert.That(tool.IsReadOnly, Is.True, $"La tool '{tool.Name}' debe ser IsReadOnly.");
            }
        }
    }
}
