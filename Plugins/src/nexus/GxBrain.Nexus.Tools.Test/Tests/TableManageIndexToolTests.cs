using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Transaction;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>
    /// table_manage_index: formato del pedido, sin KB. Que el índice quede enlazado a la tabla solo se puede
    /// probar en vivo.
    /// </summary>
    [TestFixture]
    public class TableManageIndexToolTests
    {
        [TestCase("list", null, null)]
        [TestCase("create", "UCLIENTEEMAIL", "ClienteEmail")]
        [TestCase("create", "UCLIENTEEMAIL", "ClienteEmail, ClienteId")]
        [TestCase("drop", "UCLIENTEEMAIL", null)]
        public void FormatoValido(string action, string name, string columns)
            => Assert.That(IndexRequestValidator.Validate(action, name, columns), Is.Null);

        [TestCase("create", null, "ClienteEmail", "indexName")]
        [TestCase("drop", " ", null, "indexName")]
        [TestCase("create", "U", " , ", "columns")]
        [TestCase("create", "1U", "ClienteEmail", "no es un nombre")]
        [TestCase("create", "U CLIENTE", "ClienteEmail", "no es un nombre")]
        [TestCase("create", "U", "ClienteEmail,clienteemail", "repetido")]
        [TestCase("borrar", "U", null, "desconocida")]
        public void FormatoInvalido(string action, string name, string columns, string fragment)
            => Assert.That(IndexRequestValidator.Validate(action, name, columns), Does.Contain(fragment));

        [Test]
        public void Tool_RechazaElFormatoAntesDeBuscarLaKb()
        {
            var r = new TableManageIndexTool().Execute(new SessionContext("test-index", "Data Source=test"),
                new Dictionary<string, object>
                {
                    { "objectName", "Cliente" }, { "objectType", "Transaction" }, { "action", "create" },
                    { "indexName", "U" }, { "columns", "A,a" }
                });

            Assert.That(r.Success, Is.False);
            Assert.That(r.Error, Does.Contain("repetido"));
        }
    }
}
