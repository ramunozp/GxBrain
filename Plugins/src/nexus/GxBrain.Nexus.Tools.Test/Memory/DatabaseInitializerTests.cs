using NUnit.Framework;
using GxBrain.Memory.SqlServer;

namespace GxBrain.Nexus.Tools.Test.Memory
{
    /// <summary>
    /// Bug del escaneo: el índice Full-Text exigía el nombre fijo 'PK_PromptHistory', que las tablas
    /// con PK inline (nombre autogenerado) nunca tienen → el índice FTS no se creaba jamás. El fix busca
    /// el PK real (is_primary_key). No se puede testear el efecto en SQL sin un servidor real con FTS, así
    /// que se verifica que el script ya NO hardcodea el nombre y usa la búsqueda dinámica.
    /// </summary>
    [TestFixture]
    public class DatabaseInitializerTests
    {
        [Test]
        public void FtsIndexScript_BuscaElPkRealDinamicamente_NoUnNombreFijo()
        {
            var sql = DatabaseInitializer.FtsIndexScript;

            // Ya NO debe depender del nombre fijo (la causa del bug).
            Assert.That(sql, Does.Not.Contain("KEY INDEX PK_PromptHistory"),
                "no debe hardcodear el nombre del PK");

            // Debe descubrir el PK real y armar el CREATE con ese nombre.
            Assert.That(sql, Does.Contain("is_primary_key"), "busca el PK real");
            Assert.That(sql, Does.Contain("QUOTENAME(@pk)"), "usa el nombre real del PK");
            Assert.That(sql, Does.Contain("CREATE FULLTEXT INDEX"));
        }

        // Recreación limpia: el borrado debe quitar el índice FTS ANTES de la tabla (si no, falla el DROP TABLE)
        // y descartar las 5 tablas gb más los leftovers viejos en dbo.
        [Test]
        public void WipeScript_DropeaFtsAntes_YTodasLasTablas()
        {
            var sql = DatabaseInitializer.WipeScript;

            var idxFts   = sql.IndexOf("DROP FULLTEXT INDEX", System.StringComparison.Ordinal);
            var idxTabla = sql.IndexOf("DROP TABLE gb.GxBrain_PromptHistory", System.StringComparison.Ordinal);
            Assert.That(idxFts, Is.GreaterThanOrEqualTo(0), "dropea el índice FTS");
            Assert.That(idxTabla, Is.GreaterThan(idxFts), "el índice FTS se dropea ANTES de la tabla");

            foreach (var t in new[] { "PromptHistory", "Cache", "Settings", "SessionMemory", "RecycleBin" })
            {
                Assert.That(sql, Does.Contain("DROP TABLE gb.GxBrain_" + t), "dropea gb." + t);
                Assert.That(sql, Does.Contain("DROP TABLE dbo.GxBrain_" + t), "dropea leftover dbo." + t);
            }
        }
    }
}
