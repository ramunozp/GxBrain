using NUnit.Framework;

// Sin namespace: NUnit lo ejecuta una vez antes de TODOS los tests del ensamblado.
// Activa el AssemblyResolve de GxTestEnvironment (DLL de Artech desde la instalación de GeneXus) también
// para los tests que construyen GxBrainCoordinator sin referenciar GxTestEnvironment.
[SetUpFixture]
public class GxTestSetup
{
    [OneTimeSetUp]
    public void RegisterArtechResolver()
    {
        bool available = GxBrain.Nexus.Tools.Test.GxTestEnvironment.IsAvailable;
        TestContext.Progress.WriteLine($"[GxTestSetup] GeneXus disponible: {available} ({GxBrain.Nexus.Tools.Test.GxTestEnvironment.GxDir})");
    }
}
