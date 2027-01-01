using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Tools.Tools.Validation.Rollback;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class RollbackPlanValidatorTests
    {
        private static readonly SessionContext Session = new SessionContext("test-validar", "Data Source=test");

        private sealed class Tool : IKbTool
        {
            public string Name { get; set; }
            public string Description => "";
            public IReadOnlyList<string> ApplicableTypes => null;
            public string RequiredPart => null;
            public string DescribeAction(IReadOnlyDictionary<string, object> p) => Name;
            public bool IsReadOnly => false;
            public bool RequiresDiffApproval => false;
            public IReadOnlyList<ToolParameter> Parameters => new List<ToolParameter>();
            public ToolResult Execute(SessionContext s, IReadOnlyDictionary<string, object> p) => ToolResult.Ok(null);
        }

        private sealed class Tools : IGxToolsWrapper
        {
            public readonly List<string> Calls = new List<string>();
            public Func<string, Dictionary<string, object>, string> Fail;
            public Action<string> After;

            public ToolResult Invoke(string tool, Dictionary<string, object> p, SessionContext session)
            {
                Calls.Add(tool + ":" + (p.TryGetValue("objectName", out var n) ? n : null));
                var error = Fail?.Invoke(tool, p);
                After?.Invoke(tool);
                if (error != null) return ToolResult.Fail(error);
                return tool == "check_object_exists" ? ToolResult.Ok(new { exists = false }) : ToolResult.Ok(new { ok = true });
            }

            public IEnumerable<string> GetAvailableToolNames() => new string[0];
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string tool) => true;
            public IKbTool GetTool(string tool) => null;
        }

        // Host de mentira de la revisión final: "Proc" usa &Vuso y lo llama "Otro".
        private sealed class ReviewHost : IValidationHost, IReviewHost
        {
            private readonly Host _inner = new Host();
            public Dictionary<string, ReviewObject> Before = new Dictionary<string, ReviewObject>
            {
                { "Proc", new ReviewObject { Type = "Procedure", Name = "Proc", Parm = "in:&a" } },
                { "Otro", new ReviewObject { Type = "Procedure", Name = "Otro" } }
            };
            public string NewParm = "in:&a";
            public string Source = "";
            public Func<string, bool, IList<string>> Fails = (key, applied) => new List<string>();

            private bool Applied => _inner.Open > 0;
            public int Depth => _inner.Depth;
            public bool? IsSpecifying => false;
            public IList<string> UnsavedTabs(ICollection<string> names) => new List<string>();
            public IDictionary<string, string> Stamps(ICollection<string> names) => new Dictionary<string, string>();
            public void Begin() => _inner.Begin();
            public void RollbackTo(int baseline) => _inner.RollbackTo(baseline);
            public void Cleanup() => _inner.Cleanup();
            public object Hold(IList<ToolCallEntry> actions) => null;
            public KbSnapshot Photo(PhotoKind kind, object held) => new KbSnapshot();
            public ExecuteResult Execute(IList<ToolCallEntry> actions, Func<string> block) => _inner.Execute(actions, block);

            public IList<string> FindKeys(ICollection<string> names) => Before.Keys.Where(names.Contains).ToList();
            public ReviewObject Read(string key)
                => new ReviewObject { Type = Before[key].Type, Name = key, Parm = key == "Proc" && Applied ? NewParm : Before[key].Parm };
            public IList<string> Referencers(string key) => key == "Proc" ? new List<string> { "Otro" } : new List<string>();
            public IList<string> Errors(string key) => Fails(key, Applied);
            public string Code(string key) => Source;
            public IList<string> Variables(string key) => new List<string>();
        }

        private static DryRunResult Review(ReviewHost host, string tool = "set_part_content")
            => Validator().Validate(host, new List<ToolCallEntry> { A(tool, "Proc", "Procedure", ("variableName", "Vuso")) },
                false, default(CancellationToken));

        [Test]
        public void VariableQuitada_QueElCodigoUsa_SeRechaza()
        {
            var r = Review(new ReviewHost { Source = "// &Vuso\n&Vuso = 1" }, "remove_variable");
            Assert.That(r.Executable, Is.False);
            Assert.That(r.Errores.Single(), Does.StartWith("Procedure:Proc: ").And.Contain("&Vuso"));
            Assert.That(Review(new ReviewHost { Source = "// &Vuso\n&VusoX = 1" }, "remove_variable").Executable, Is.True);
        }

        [Test]
        public void ParmCambiado_RevisaAQuienLoLlama()
        {
            IList<string> Fails(string key, bool applied)
                => key == "Otro" && applied ? new List<string> { "faltan parámetros" } : new List<string>();
            var r = Review(new ReviewHost { NewParm = "in:&a,in:&b", Fails = Fails });
            Assert.That(r.Errores.Single(), Is.EqualTo("Procedure:Otro: quedaría con error por este cambio: faltan parámetros"));
            Assert.That(r.GroupErrors["Proc"], Has.Count.EqualTo(1));
            // Sin cambio de firma no se revisa a quien llama.
            Assert.That(Review(new ReviewHost { Fails = Fails }).Executable, Is.True);
        }

        [Test]
        public void ErrorPrevio_EsAviso_NoDelPlan()
        {
            var r = Review(new ReviewHost { Fails = (key, applied) => new List<string> { "ya estaba mal" } });
            Assert.That(r.Executable, Is.True);
            Assert.That(r.Avisos.Single(), Does.Contain("antes del plan").And.Contain("ya estaba mal"));
        }

        [Test]
        public void TopeDeObjetos_SeAvisa()
        {
            var host = new ReviewHost { NewParm = "x" };
            var review = new PlanReview(host, new List<ToolCallEntry> { A("set_part_content", "Proc", "Procedure") }, maxObjects: 0);
            host.Begin();
            review.Run(default(CancellationToken));
            host.RollbackTo(0);
            var warnings = new List<string>();
            Assert.That(review.Finish(warnings), Is.Empty);
            Assert.That(warnings.Single(), Does.Contain("sin revisar"));
        }

        private sealed class Host : IValidationHost
        {
            public readonly Tools Tools = new Tools();
            public readonly List<string> Log = new List<string>();
            public bool? Specifying = false;
            public List<string> Unsaved = new List<string>();
            public int Open;
            public bool VersionChanges;

            public int Depth => Open;
            public bool? IsSpecifying => Specifying;
            public IList<string> UnsavedTabs(ICollection<string> names) => Unsaved;
            public IDictionary<string, string> Stamps(ICollection<string> names)
                => new Dictionary<string, string> { { "Transaction:Pais", VersionChanges && Log.Contains("rollback") ? "2" : "1" } };
            public void Begin() { Log.Add("begin"); Open++; }
            public void RollbackTo(int baseline) { Log.Add("rollback"); Open = baseline; }
            public void Cleanup() => Log.Add("cleanup");
            public object Hold(IList<ToolCallEntry> actions) => null;
            public KbSnapshot Photo(PhotoKind kind, object held) => new KbSnapshot();

            public ExecuteResult Execute(IList<ToolCallEntry> actions, Func<string> blockReason)
                => new ExecutionEngine(new Guard(Tools, blockReason), new RollbackManager(), batchScope: () => null)
                    { CallerUndoes = true }.Execute(Session, actions);
        }

        // Mismo filtro que GuardedToolsWrapper.
        private sealed class Guard : IGxToolsWrapper
        {
            private readonly Tools _inner;
            private readonly Func<string> _block;
            public Guard(Tools inner, Func<string> block) { _inner = inner; _block = block; }
            public ToolResult Invoke(string tool, Dictionary<string, object> p, SessionContext s)
            {
                var reason = _block() ?? ValidationWriteGuard.Apply(tool, p);
                return reason != null ? ToolResult.Fail(reason) : _inner.Invoke(tool, p, s);
            }
            public IEnumerable<string> GetAvailableToolNames() => _inner.GetAvailableToolNames();
            public IEnumerable<ToolSchema> GetToolSchemas() => _inner.GetToolSchemas();
            public bool IsWriteTool(string tool) => true;
            public IKbTool GetTool(string tool) => null;
        }

        private static ToolCallEntry A(string tool, string name, string type, params (string k, object v)[] extra)
        {
            var p = new Dictionary<string, object> { { "objectName", name }, { "objectType", type } };
            foreach (var (k, v) in extra) p[k] = v;
            return new ToolCallEntry { Tool = tool, Parameters = p };
        }

        private static List<ToolCallEntry> Plan() => new List<ToolCallEntry>
        {
            A("create_object", "Pais", "Transaction"),
            A("add_rule", "Pais", "Transaction", ("ruleText", "x;")),
            A("create_object", "Cliente", "Transaction"),
            A("add_transaction_attribute", "Cliente", "Transaction", ("attributeName", "PaisId")),
            A("create_object", "Producto", "Transaction"),
            A("add_rule", "Producto", "Transaction", ("ruleText", "y;"))
        };

        private static RollbackPlanValidator Validator() => new RollbackPlanValidator(n => new Tool { Name = n });

        private static DryRunResult Run(Host host, List<ToolCallEntry> plan, RollbackPlanValidator v = null,
            CancellationToken token = default(CancellationToken), bool readOnly = false)
            => (v ?? Validator()).Validate(host, plan, readOnly, token);

        [Test]
        public void PlanCorrecto_Ejecutable_YSiempreDeshace()
        {
            var host = new Host();
            var r = Run(host, Plan());
            Assert.That(r.Executable, Is.True);
            Assert.That(host.Log, Is.EqualTo(new[] { "begin", "rollback", "cleanup" }));
            Assert.That(r.GroupErrors.Keys, Is.EquivalentTo(new[] { "Pais", "Cliente", "Producto" }));
        }

        [Test]
        public void Error_SigueConLosIndependientes_SinDerivados_YSinDeshacerAccionPorAccion()
        {
            var host = new Host();
            host.Tools.Fail = (tool, p) => tool == "create_object" && "Pais".Equals(p["objectName"]) ? "nombre inválido"
                : tool == "add_rule" && "Producto".Equals(p["objectName"]) ? "regla inválida" : null;
            var r = Run(host, Plan());
            // Cliente usa PaisId (clave que Pais no llegó a crear): no se valida. Producto sí.
            Assert.That(r.Errores, Is.EqualTo(new[] { "Transaction:Pais: nombre inválido", "Transaction:Producto: regla inválida" }));
            Assert.That(host.Tools.Calls.Any(c => c.EndsWith(":Cliente")), Is.False);
            Assert.That(host.Tools.Calls.Any(c => c.StartsWith("delete_object")), Is.False);
            Assert.That(r.Executable, Is.False);
        }

        [Test]
        public void SinCallerUndoes_ElMotorBorra_YElFiltroEvitaLaPapelera()
        {
            var tools = new Tools { Fail = (tool, p) => tool == "add_rule" ? "mal" : null };
            object skip = null;
            tools.Fail = (tool, p) =>
            {
                if (tool == "delete_object") p.TryGetValue("skipRecycleBin", out skip);
                return tool == "add_rule" ? "mal" : null;
            };
            new ExecutionEngine(new Guard(tools, () => null), new RollbackManager(), batchScope: () => null)
                .Execute(Session, Plan().Take(2).ToList());
            Assert.That(tools.Calls, Does.Contain("delete_object:Pais"));
            Assert.That(skip, Is.EqualTo(true));
        }

        [Test]
        public void Papelera_RestaurarYVaciar_NoSeEjecutan()
        {
            Assert.That(ValidationWriteGuard.Apply("restore_object", null), Is.Not.Null);
            Assert.That(ValidationWriteGuard.Apply("empty_recycle_bin", null), Is.Not.Null);
        }

        [Test]
        public void VersionDistintaTrasDeshacer_ErrorYQuedaApagado()
        {
            var validator = Validator();
            var host = new Host { VersionChanges = true };
            Assert.Throws<ValidationBlockedException>(() => Run(host, Plan(), validator));
            Assert.That(validator.Disabled, Is.True);
            Assert.That(Run(new Host(), Plan(), validator), Is.Null);
        }

        [Test]
        public void NoEmpieza_ConEspecificacion_PestanasSinGuardar_OTransaccionAbierta()
        {
            foreach (var host in new[] { new Host { Specifying = true }, new Host { Unsaved = { "Pais" } }, new Host { Open = 1 } })
            {
                Assert.Throws<ValidationBlockedException>(() => Run(host, Plan()));
                Assert.That(host.Log, Is.Empty);
            }
        }

        [Test]
        public void SoloLectura_NoToca()
        {
            var host = new Host();
            Assert.Throws<ValidationBlockedException>(() => Run(host, Plan(), readOnly: true));
            Assert.That(host.Log, Is.Empty);
        }

        [Test]
        public void TipoNoAdmitido_ElPlanEnteroVaPorTemporales()
        {
            var host = new Host();
            var plan = Plan();
            plan.Add(A("create_object", "Mapa", "UserControl"));
            Assert.That(Run(host, plan), Is.Null);
            Assert.That(host.Log, Is.Empty);
        }

        [Test]
        public void Cancelar_DetieneEntreAcciones_YDeshace()
        {
            var host = new Host();
            var cancel = new CancellationTokenSource();
            host.Tools.After = tool => cancel.Cancel();
            Assert.Throws<OperationCanceledException>(() => Run(host, Plan(), token: cancel.Token));
            Assert.That(host.Tools.Calls.Count, Is.EqualTo(1));
            Assert.That(host.Log, Is.EqualTo(new[] { "begin", "rollback", "cleanup" }));
        }

        [Test]
        public void Arbol_NodoInexistenteORepetido_EsFallo()
        {
            var id = Guid.NewGuid();
            TreeEntry Node(string parent, bool exists) => new TreeEntry { Parent = parent, Guid = id, Name = "CRM", Exists = exists };
            Assert.That(TreeProblems.Find(new[] { Node("", true), Node(".0", true) }), Is.Empty);
            Assert.That(TreeProblems.Find(new[] { Node("", true), Node("", true) }).Single(), Does.Contain("repetido"));
            Assert.That(TreeProblems.Find(new[] { Node("", false) }).Single(), Does.Contain("no existe"));
        }
    }
}
