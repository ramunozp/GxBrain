using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Transaction;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Parámetro 'autonumber' de add_transaction_attribute: cuándo aplica y que entra en el lote.</summary>
    [TestFixture]
    public class AutonumberRuleTests
    {
        [TestCase(true, true, 0, true)]
        [TestCase(false, true, 0, false)]
        [TestCase(true, false, 0, false)]
        [TestCase(true, true, 2, false)]
        public void SoloClaveNumericaSinDecimales(bool isKey, bool isNumeric, int decimals, bool applies)
            => Assert.That(AutonumberRule.Check("ClienteId", isKey, isNumeric, decimals) == null, Is.EqualTo(applies));

        [Test]
        public void ElLoteSigueAgrupandoLaCreacionConLaClaveAutonumerica()
        {
            var actions = new List<ToolCallEntry>
            {
                new ToolCallEntry { Tool = "create_object", Parameters = new Dictionary<string, object>
                    { { "objectName", "Cliente" }, { "objectType", "Transaction" } } },
                new ToolCallEntry { Tool = "add_transaction_attribute", Parameters = new Dictionary<string, object>
                    { { "objectName", "Cliente" }, { "objectType", "Transaction" }, { "attributeName", "ClienteId" },
                      { "isPrimaryKey", true }, { "autonumber", true } } }
            };

            Assert.That(TransactionBatch.Length(actions, 0), Is.EqualTo(2));
        }

        [Test]
        public void LaToolExponeElParametro()
            => Assert.That(new AddTransactionAttributeTool().Parameters,
                Has.Some.Matches<ToolParameter>(p => p.Name == "autonumber" && !p.Required));
    }
}
