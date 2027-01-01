using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Tools.Tools.Navigation;
using GxBrain.Nexus.Tools.Tools.Registry;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// SubType Group dentro de un plan por fases: sus acciones usan 'groupName' y antes el filtro las
    /// descartaba, así que la fase no se podía aplicar ni avanzar.
    /// </summary>
    [TestFixture]
    public class PhaseSubtypeGroupTests
    {
        // Tool real con la consulta a la KB sustituida.
        private sealed class FakeExists : CheckObjectExistsTool
        {
            private readonly string _existing; // "tipo:nombre"
            public FakeExists(string existing) { _existing = existing; }

            protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> p)
            {
                var type = GetString(p, "objectType");
                var name = GetString(p, "objectName");
                var exists = _existing != null && (type == null ? _existing.EndsWith(":" + name) : _existing == type + ":" + name);
                return ToolResult.Ok(new { exists });
            }
        }

        private static GxToolsWrapper KbWith(string existing)
        {
            var registry = new ToolRegistry();
            var tools = (Dictionary<string, IKbTool>)typeof(ToolRegistry).GetField("_tools", Private).GetValue(registry);
            tools["check_object_exists"] = new FakeExists(existing);
            return new GxToolsWrapper(registry);
        }

        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        private static GxBrainCoordinator Coordinator(GxToolsWrapper tools = null)
        {
            var c = new GxBrainCoordinator(new SessionContext("test", "Data Source=test"));
            var po = new PhaseOrchestrator(new RollbackManager());
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number = 1, Description = "Grupo", ObjectNames = new List<string> { "PaisDestino" } },
                new PhaseDefinition { Number = 2, Description = "Trn", ObjectNames = new List<string> { "Envio" } }
            }, origin: "terminal");
            typeof(GxBrainCoordinator).GetField("_phaseOrch", Private).SetValue(c, po);
            if (tools != null) typeof(GxBrainCoordinator).GetField("_toolsWrapper", Private).SetValue(c, tools);
            return c;
        }

        private static object Call(GxBrainCoordinator c, string method, params object[] args)
        {
            var m = typeof(GxBrainCoordinator).GetMethod(method, Private);
            Assert.IsNotNull(m, method + " no encontrado por reflexión.");
            return m.Invoke(c, args);
        }

        private static ToolCallEntry Group(string tool, string name) => new ToolCallEntry
            { Tool = tool, Parameters = new Dictionary<string, object> { { "groupName", name } } };

        private static ToolCallEntry Trn(string tool, string name) => new ToolCallEntry
            { Tool = tool, Parameters = new Dictionary<string, object> { { "objectName", name }, { "objectType", "Transaction" } } };

        [Test]
        public void Filtro_ConservaElGrupoDeLaFase_YDescartaLoDemas()
        {
            var actions = new List<ToolCallEntry>
                { Group("create_subtype_group", "PaisDestino"), Group("create_subtype_group", "Otro"), Trn("create_object", "Envio") };

            var kept = (List<ToolCallEntry>)Call(Coordinator(), "FilterActionsToCurrentPhase", actions, "");

            Assert.That(kept, Is.EqualTo(new[] { actions[0] }));
        }

        [Test]
        public void Avance_ReconoceElGrupoDeLaFase()
        {
            Assert.That(Call(Coordinator(), "ActionsMatchCurrentPhase", new List<ToolCallEntry> { Group("add_subtype", "PaisDestino") }), Is.True);
            Assert.That(Call(Coordinator(), "ActionsMatchCurrentPhase", new List<ToolCallEntry> { Group("add_subtype", "Otro") }), Is.False);
        }

        [Test]
        public void AgruparPorObjeto_SeparaCadaGrupo()
        {
            var groups = (Dictionary<(string objType, string objName), List<ToolCallEntry>>)Call(null, "GroupActionsByObject",
                new List<ToolCallEntry> { Trn("create_object", "Envio"), Group("create_subtype_group", "PaisDestino"), Group("create_subtype_group", "PaisOrigen") });

            Assert.That(groups.Keys, Is.EquivalentTo(new[] { ("Transaction", "Envio"), ("Group", "PaisDestino"), ("Group", "PaisOrigen") }));
        }

        [Test]
        public void FaltaCrear_ElGrupoLoCreaElPropioPlan()
        {
            var actions = new List<ToolCallEntry> { Group("create_subtype_group", "PaisDestino"), Group("add_subtype", "PaisDestino") };
            Assert.That(Call(Coordinator(KbWith(null)), "PhaseActionsMissingCreate", actions), Is.False);
        }

        [Test]
        public void FaltaCrear_AddSubtypeSobreGrupoInexistente_AunqueHayaOtroObjetoConEseNombre()
        {
            var actions = new List<ToolCallEntry> { Group("add_subtype", "PaisDestino") };

            Assert.That(Call(Coordinator(KbWith("Transaction:PaisDestino")), "PhaseActionsMissingCreate", actions), Is.True);
            Assert.That(Call(Coordinator(KbWith("Group:PaisDestino")), "PhaseActionsMissingCreate", actions), Is.False);
        }

        private static ToolCallEntry Prop(string name, string type, string prop) => new ToolCallEntry
        {
            Tool = "update_object_property",
            Parameters = new Dictionary<string, object>
                { { "objectName", name }, { "objectType", type }, { "propertyName", prop }, { "propertyValue", "X" } }
        };

        private static ToolCallEntry Attr(string trn, string attr) => new ToolCallEntry
        {
            Tool = "add_transaction_attribute",
            Parameters = new Dictionary<string, object>
                { { "objectName", trn }, { "objectType", "Transaction" }, { "attributeName", attr }, { "dataType", "VarChar" } }
        };

        // La PK automática "{Trn}Id" de una transacción del plan: un update_object_property sobre ella
        // (ej. AUTONUMBER/Length) no debe rechazarse como objeto faltante. KbWith(null) = la KB no tiene nada.
        [Test]
        public void FaltaCrear_PkAutomaticaDeTrnNueva_NoSeRechaza()
        {
            var actions = new List<ToolCallEntry>
                { Trn("create_object", "Trn"), Prop("TrnId", "Attribute", "AUTONUMBER") };

            Assert.That(Call(Coordinator(KbWith(null)), "PhaseActionsMissingCreate", actions), Is.False);
        }

        // Un atributo que el propio plan agrega: una acción posterior sobre él tampoco se rechaza.
        [Test]
        public void FaltaCrear_AtributoAgregadoPorElPlan_NoSeRechaza()
        {
            var actions = new List<ToolCallEntry>
                { Trn("create_object", "Trn"), Attr("Trn", "TrnNombre"), Prop("TrnNombre", "Attribute", "Length") };

            Assert.That(Call(Coordinator(KbWith(null)), "PhaseActionsMissingCreate", actions), Is.False);
        }

        // Regresión: un update_object_property sobre un objeto que el plan NO crea y no existe sí se rechaza.
        [Test]
        public void FaltaCrear_PropiedadSobreObjetoInexistente_SeRechaza()
        {
            var actions = new List<ToolCallEntry> { Prop("NoExiste", "Transaction", "Description") };

            Assert.That(Call(Coordinator(KbWith(null)), "PhaseActionsMissingCreate", actions), Is.True);
        }

        // Autonumber en la clave de una transacción nueva: es parte de esa transacción, no otro objeto ni otra fase.
        [Test]
        public void Fases_PropiedadDeLaClaveVaConSuTransaccion()
        {
            var actions = new List<ToolCallEntry>
            {
                Trn("create_object", "Envio"), Attr("Envio", "EnvioFecha"), Prop("EnvioId", "Attribute", "AUTONUMBER"),
                Trn("create_object", "Ruta"), Prop("RutaId", "Attribute", "AUTONUMBER")
            };

            var groups = (Dictionary<(string objType, string objName), List<ToolCallEntry>>)Call(null, "GroupActionsByPhaseObject", actions);

            Assert.That(groups.Keys, Is.EquivalentTo(new[] { ("Transaction", "Envio"), ("Transaction", "Ruta") }));
            Assert.That(groups[("Transaction", "Envio")], Has.Member(actions[2]));
            Assert.That(groups[("Transaction", "Ruta")], Has.Member(actions[4]));
        }

        // Un atributo que el plan NO crea sigue siendo un objeto aparte.
        [Test]
        public void Fases_PropiedadDeAtributoAjenoSigueAparte()
        {
            var actions = new List<ToolCallEntry> { Trn("create_object", "Envio"), Prop("OtroAtributo", "Attribute", "Length") };

            var groups = (Dictionary<(string objType, string objName), List<ToolCallEntry>>)Call(null, "GroupActionsByPhaseObject", actions);

            Assert.That(groups.Count, Is.EqualTo(2));
        }

        // Con la fase de 'Envio' activa, el Autonumber de EnvioId no se descarta como fuera de alcance y cuenta para avanzar.
        [Test]
        public void Filtro_ConservaLaPropiedadDeLaClaveDeLaTransaccionDeLaFase()
        {
            var c = Coordinator();
            ((PhaseOrchestrator)typeof(GxBrainCoordinator).GetField("_phaseOrch", Private).GetValue(c)).AdvanceToNextPhase();
            var actions = new List<ToolCallEntry> { Trn("create_object", "Envio"), Prop("EnvioId", "Attribute", "AUTONUMBER") };

            var kept = (List<ToolCallEntry>)Call(c, "FilterActionsToCurrentPhase", actions, "");

            Assert.That(kept, Is.EqualTo(actions));
        }

        // La fase nombra solo la transacción; el SubType Group cuyos subtipos usa esa transacción es parte de
        // la fase. Descartarlo dejaba a la transacción con subtipos inexistentes y el plan se rechazaba.
        [Test]
        public void Filtro_ConservaElGrupoQueUsaLaTransaccionDeLaFase_AunqueLaFaseNoLoNombre()
        {
            var c = Coordinator();
            ((PhaseOrchestrator)typeof(GxBrainCoordinator).GetField("_phaseOrch", Private).GetValue(c)).AdvanceToNextPhase();
            var grupoUsado = new ToolCallEntry { Tool = "create_subtype_group", Parameters = new Dictionary<string, object>
                { { "groupName", "EnvioOrigen" }, { "subtypes", "EnvioOrigenId:OrigenId, EnvioOrigenNombre:OrigenNombre" } } };
            var grupoAjeno = new ToolCallEntry { Tool = "create_subtype_group", Parameters = new Dictionary<string, object>
                { { "groupName", "OtroGrupo" }, { "subtypes", "OtroSubId:OrigenId" } } };
            var subtipo = new ToolCallEntry { Tool = "add_transaction_attribute", Parameters = new Dictionary<string, object>
                { { "objectName", "Envio" }, { "objectType", "Transaction" }, { "attributeName", "EnvioOrigenId" } } };
            var crear = Trn("create_object", "Envio");
            var actions = new List<ToolCallEntry> { grupoUsado, grupoAjeno, crear, subtipo };

            var kept = (List<ToolCallEntry>)Call(c, "FilterActionsToCurrentPhase", actions, "");

            Assert.That(kept, Is.EqualTo(new List<ToolCallEntry> { grupoUsado, crear, subtipo }));
            Assert.That(Call(c, "ActionsMatchCurrentPhase", new List<ToolCallEntry> { grupoUsado, subtipo }), Is.True);
        }

        private static ToolCallEntry NewGroup(string name, string subtypes) => new ToolCallEntry
        {
            Tool = "create_subtype_group",
            Parameters = new Dictionary<string, object> { { "groupName", name }, { "subtypes", subtypes } }
        };

        private static List<PhaseDefinition> Phases(List<ToolCallEntry> actions)
            => (List<PhaseDefinition>)Call(null, "BuildPhasesFromActions", actions, "es");

        // El grupo comparte fase con la primera Transaction que usa sus subtipos; la referenciada va antes.
        [Test]
        public void Fases_OrdenPorDependencias_YElGrupoConLaPrimeraTransaccionQueLoUsa()
        {
            var actions = new List<ToolCallEntry>
            {
                Trn("create_object", "Envio"), Attr("Envio", "EnvioOrigenId"), Attr("Envio", "RutaId"),
                Trn("create_object", "Ruta"),
                Trn("create_object", "Ciudad"),
                NewGroup("EnvioOrigen", "EnvioOrigenId:CiudadId"),
                Trn("create_object", "Retorno"), Attr("Retorno", "EnvioOrigenId")
            };

            var phases = Phases(actions);

            Assert.That(phases.Select(p => string.Join(",", p.ObjectNames)),
                Is.EqualTo(new[] { "Ruta,Ciudad", "Envio,EnvioOrigen", "Retorno" }));
        }

        [Test]
        public void Fases_ReferenciaCircular_QuedaEnUnaSolaFase()
        {
            var actions = new List<ToolCallEntry>
            {
                Trn("create_object", "Envio"), Attr("Envio", "RutaId"),
                Trn("create_object", "Ruta"), Attr("Ruta", "EnvioId"),
                Trn("create_object", "Ciudad")
            };

            var phases = Phases(actions);

            Assert.That(phases.Select(p => string.Join(",", p.ObjectNames)), Is.EqualTo(new[] { "Envio,Ruta,Ciudad" }));
        }

        [Test]
        public void Orden_ElGrupoSeAdelantaALaTransaccionQueLoUsa()
        {
            var crear = Trn("create_object", "Envio");
            var subtipo = Attr("Envio", "EnvioOrigenId");
            var grupo = NewGroup("EnvioOrigen", "EnvioOrigenId:CiudadId");

            var ordered = GxBrain.Core.Tools.PhasePlanner.OrderGroupsBeforeUse(new List<ToolCallEntry> { crear, subtipo, grupo });

            Assert.That(ordered, Is.EqualTo(new[] { grupo, crear, subtipo }));
        }

        // Autorreferencia: el grupo necesita la clave que crea la propia transacción.
        [Test]
        public void Orden_ConAutorreferencia_ElGrupoQuedaTrasCrearLaClave()
        {
            var crear = Trn("create_object", "Empleado");
            var subtipo = Attr("Empleado", "EmpleadoJefeId");
            var grupo = NewGroup("EmpleadoJefe", "EmpleadoJefeId:EmpleadoId");

            var ordered = GxBrain.Core.Tools.PhasePlanner.OrderGroupsBeforeUse(new List<ToolCallEntry> { crear, subtipo, grupo });

            Assert.That(ordered, Is.EqualTo(new[] { crear, grupo, subtipo }));
        }

        // Los temporales de validación de GxBrain no llegan al inventario que ve el modelo.
        [Test]
        public void Inventario_OcultaLosTemporalesInternos()
        {
            var inv = GxBrain.Cortex.Context.InventoryBuilder.Build(new[]
            {
                new GxBrain.Cortex.Context.KbObjectInfo("Cliente", "Transaction", null),
                new GxBrain.Cortex.Context.KbObjectInfo(GxBrain.Core.Tools.InternalObjectNames.TempPrefix + "Cliente", "Transaction", null)
            });

            Assert.That(inv.Select(i => i.Name), Is.EqualTo(new[] { "Cliente" }));
        }
    }
}
