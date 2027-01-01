using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Objeto de cada acción de un plan: 'objectName' o, en SubType Group, 'groupName'.</summary>
    [TestFixture]
    public class ActionTargetTests
    {
        private static ToolCallEntry A(string tool, params (string k, object v)[] pars)
        {
            var d = new Dictionary<string, object>();
            foreach (var p in pars) d[p.k] = p.v;
            return new ToolCallEntry { Tool = tool, Parameters = d };
        }

        [Test]
        public void ObjectName_TienePrioridad()
        {
            var a = A("add_rule", ("objectName", "Cliente"), ("objectType", "Transaction"));
            Assert.That(ActionTarget.NameOf(a), Is.EqualTo("Cliente"));
            Assert.That(ActionTarget.TypeOf(a), Is.EqualTo("Transaction"));
        }

        [TestCase("create_subtype_group")]
        [TestCase("add_subtype")]
        public void SinObjectName_UsaGroupName(string tool)
        {
            var a = A(tool, ("groupName", "Destino"));
            Assert.That(ActionTarget.NameOf(a), Is.EqualTo("Destino"));
            Assert.That(ActionTarget.TypeOf(a), Is.EqualTo("Group"));
        }

        [Test]
        public void SinNombre_DevuelveNull()
        {
            Assert.That(ActionTarget.NameOf(null), Is.Null);
            Assert.That(ActionTarget.NameOf(new ToolCallEntry { Tool = "x", Parameters = null }), Is.Null);
            Assert.That(ActionTarget.NameOf(A("x", ("objectName", " "))), Is.Null);
            Assert.That(ActionTarget.TypeOf(A("add_rule", ("objectName", "Cliente"))), Is.Null);
        }

        [TestCase("create_object", true)]
        [TestCase("gxbrain_create_subtype_group", true)]
        [TestCase("add_subtype", false)]
        [TestCase("restore_object", false)]
        public void CreatesObject(string tool, bool expected)
            => Assert.That(ActionTarget.CreatesObject(A(tool)), Is.EqualTo(expected));
    }
}
