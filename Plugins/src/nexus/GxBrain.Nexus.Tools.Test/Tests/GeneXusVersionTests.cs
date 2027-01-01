using GxBrain.Nexus.Tools.Infrastructure;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class GeneXusVersionTests
    {
        [Test]
        public void SinGeneXusEnLaCarpeta_DevuelveLaVersionCompilada()
        {
#if GX16
            Assert.That(GeneXusVersion.Major, Is.EqualTo("16"));
#else
            Assert.That(GeneXusVersion.Major, Is.EqualTo("18"));
#endif
            Assert.That(GeneXusVersion.FromDirectory(TestContext.CurrentContext.TestDirectory + @"\no-existe"),
                Is.EqualTo(GeneXusVersion.Major));
        }

        [TestCase("18.0.16.1+abc", "18.0.16.1")]
        [TestCase("16.0.1.2", "16.0.1.2")]
        public void Clean_QuitaElSufijo(string entrada, string esperado) =>
            Assert.That(GeneXusVersion.Clean(entrada), Is.EqualTo(esperado));

        [Test]
        public void ConGeneXusInstalado_LeeLaVersionDeEsaCarpeta()
        {
            var dir = @"C:\GeneXus\" + GeneXusVersion.Major;
            if (!System.IO.File.Exists(dir + @"\GeneXus.exe")) Assert.Ignore("No hay GeneXus en " + dir);
            Assert.That(GeneXusVersion.FromDirectory(dir), Does.StartWith(GeneXusVersion.Major + "."));
        }
    }
}
