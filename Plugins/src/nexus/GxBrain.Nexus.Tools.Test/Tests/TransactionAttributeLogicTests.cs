using System;
using System.Collections.Generic;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Transaction;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class TransactionAttributeLogicTests
    {
        [Test]
        public void NameLengthProperties_UsanLosIdsDelModelo()
        {
            Assert.AreEqual("ATTNAME_LEN", KbToolBase.SignificantAttributeNameLengthProperty);
            Assert.AreEqual("TBLNAME_LEN", KbToolBase.SignificantTableNameLengthProperty);
            Assert.AreEqual("OBJNAME_LEN", KbToolBase.SignificantObjectNameLengthProperty);
        }

        [Test]
        public void FindByName_IgnoraMayusculas()
        {
            var items = new[] { "ItemId", "ItemName" };
            Assert.AreEqual("ItemName", TransactionLevelAttributes.FindByName(items, i => i, "itemname"));
        }

        [Test]
        public void FindByName_SinCoincidencia_DevuelveNull()
        {
            var items = new[] { "ItemId" };
            Assert.IsNull(TransactionLevelAttributes.FindByName(items, i => i, "Item"));
        }

        [Test]
        public void RunReversed_OrdenInversoYSigueAnteUnFallo()
        {
            var log = new List<int>();
            var errors = new List<Exception>();
            var actions = new List<Action>
            {
                () => log.Add(1),
                null,
                () => throw new InvalidOperationException("x"),
                () => log.Add(4)
            };

            UndoSequence.RunReversed(actions, errors.Add);

            CollectionAssert.AreEqual(new[] { 4, 1 }, log);
            Assert.AreEqual(1, errors.Count);
        }
    }
}
