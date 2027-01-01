using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Fases por capas de dependencia, incluidas las llamadas y el acceso a datos del código.</summary>
    [TestFixture]
    public class PhaseLayerTests
    {
        private static ToolCallEntry Call(string tool, params (string Key, string Value)[] p)
            => new ToolCallEntry { Tool = tool, Parameters = p.ToDictionary(x => x.Key, x => (object)x.Value) };

        private static ToolCallEntry Create(string type, string name)
            => Call("create_object", ("objectType", type), ("objectName", name));

        private static ToolCallEntry Attr(string trn, string attr)
            => Call("add_transaction_attribute", ("objectType", "Transaction"), ("objectName", trn), ("attributeName", attr));

        private static ToolCallEntry Rule(string name, string rule)
            => Call("add_rule", ("objectType", "Transaction"), ("objectName", name), ("rule", rule));

        private static ToolCallEntry Source(string name, string code)
            => Call("set_part_content", ("objectType", "Procedure"), ("objectName", name),
                ("partName", "SourcePart"), ("content", code));

        private static List<PhaseUnit> Build(List<ToolCallEntry> actions, int max = PhasePlanner.DefaultMaxObjectsPerPhase)
            => PhasePlanner.Build(actions.GroupBy(a => ((string)a.Parameters["objectType"], (string)a.Parameters["objectName"]))
                .Select(g => (g.Key.Item1, g.Key.Item2, g.ToList())).ToList(), max);

        private static string[] Names(List<PhaseUnit> phases)
            => phases.Select(p => string.Join(",", p.Objects.Select(o => o.Name))).ToArray();

        private static List<ToolCallEntry> Crm(out ToolCallEntry rule, out ToolCallEntry createProcedure, out ToolCallEntry source)
        {
            rule = Rule("Oportunidad", "CrearSeguimiento.Call(OportunidadId, ClienteId) on AfterInsert;");
            createProcedure = Create("Procedure", "CrearSeguimiento");
            source = Source("CrearSeguimiento",
                "New\n  OportunidadId = &OportunidadId\n  ActividadFecha = &Today\n  TipoActividad = 'Cliente'\nEndNew");
            return new List<ToolCallEntry>
            {
                Create("Module", "CRM"), Create("Domain", "EtapaOportunidad"), Create("Domain", "TipoActividad"),
                Create("Transaction", "Vendedor"), Create("Transaction", "Producto"), Create("Transaction", "Cliente"),
                Create("Transaction", "Oportunidad"), Attr("Oportunidad", "ClienteId"), Attr("Oportunidad", "VendedorId"),
                Attr("Oportunidad", "ProductoId"), rule,
                Create("Transaction", "Actividad"), Attr("Actividad", "OportunidadId"), Attr("Actividad", "ActividadFecha"),
                createProcedure, source
            };
        }

        [Test]
        public void PlanCrm_AgrupaPorCapas_YElCicloQuedaJunto()
        {
            var actions = Crm(out var rule, out var createProcedure, out var source);

            var phases = Build(actions);

            Assert.That(Names(phases), Is.EqualTo(new[]
            {
                "CRM,EtapaOportunidad,TipoActividad,Vendedor,Producto,Cliente",
                "Oportunidad,Actividad,CrearSeguimiento"
            }));
            var run = phases[1].Actions;
            Assert.That(run.IndexOf(rule), Is.GreaterThan(run.IndexOf(createProcedure)));
            Assert.That(run.IndexOf(rule), Is.GreaterThan(run.IndexOf(source)));
            Assert.That(run.Last(), Is.SameAs(rule));
        }

        // El orden que de verdad se ejecuta es el del plan filtrado: la regla también se atrasa ahí.
        [Test]
        public void PlanCrm_EnElOrdenDelPlan_LaLlamadaPasaAlFinal()
        {
            var actions = Crm(out var rule, out _, out _);

            var ordered = PhasePlanner.OrderGroupsBeforeUse(actions);

            Assert.That(ordered.Last(), Is.SameAs(rule));
            Assert.That(ordered, Is.EquivalentTo(actions));
        }

        [TestCase("Avisar.Call(ClienteId);")]
        [TestCase("Avisar(ClienteId) on AfterInsert;")]
        [TestCase("&x = Avisar.Udp(ClienteId);")]
        [TestCase("Avisar.Submit(ClienteId);")]
        [TestCase("call(Avisar, ClienteId);")]
        [TestCase("CRM.Avisar.Call(ClienteId);")]
        public void SinCiclo_ElProcedimientoLlamadoVaEnUnaFaseAnterior(string code)
        {
            var actions = new List<ToolCallEntry>
            {
                Create("Module", "CRM"), Create("Transaction", "Cliente"), Rule("Cliente", code), Create("Procedure", "Avisar")
            };

            Assert.That(Names(Build(actions)), Is.EqualTo(new[] { "CRM,Avisar", "Cliente" }));
        }

        [TestCase("// Avisar.Call(ClienteId)")]
        [TestCase("/* Avisar(1) */")]
        [TestCase("msg('Avisar.Call()');")]
        [TestCase("&Avisar.Call();")]
        [TestCase("&x.Avisar();")]
        [TestCase("AvisarTodos.Call();")]
        public void ComentariosCadenasYParecidos_NoSonDependencia(string code)
        {
            var actions = new List<ToolCallEntry>
                { Create("Transaction", "Cliente"), Rule("Cliente", code), Create("Procedure", "Avisar") };

            Assert.That(Names(Build(actions)), Is.EqualTo(new[] { "Cliente,Avisar" }));
        }

        [TestCase("For each\n  print ClienteNombre\nendfor", new[] { "Cliente", "Listar" })]
        [TestCase("&Item = new()\n&Item.ClienteNombre = 'x'", new[] { "Cliente,Listar" })]
        public void AccesoADatos_DependeDeLaTransaccion(string code, string[] expected)
        {
            var actions = new List<ToolCallEntry>
                { Create("Procedure", "Listar"), Source("Listar", code), Create("Transaction", "Cliente"), Attr("Cliente", "ClienteNombre") };

            var phases = Build(actions);

            Assert.That(Names(phases).Length, Is.EqualTo(expected.Length));
            Assert.That(phases.SelectMany(p => p.Objects.Select(o => o.Name)), Is.EquivalentTo(new[] { "Cliente", "Listar" }));
            if (expected.Length == 2) Assert.That(Names(phases), Is.EqualTo(expected));
        }

        [Test]
        public void Tope_ParteLaCapaSinRomperElOrden()
        {
            var actions = Enumerable.Range(1, 5).Select(i => Create("Transaction", "T" + i)).ToList();

            Assert.That(Names(Build(actions, 2)), Is.EqualTo(new[] { "T1,T2", "T3,T4", "T5" }));
        }
    }
}
