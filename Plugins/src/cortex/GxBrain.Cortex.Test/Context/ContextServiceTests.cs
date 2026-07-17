using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class ContextServiceTests
    {
        private string _dir;

        [SetUp]
        public void SetUp() => _dir = Path.Combine(Path.GetTempPath(), "gxbrain-cortex-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown() { try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { } }

        // Fake del lector de KB: devuelve lo que le pasemos, sin GeneXus.
        private sealed class FakeKbReader : IKbReader
        {
            private readonly IReadOnlyList<KbObjectInfo> _objs;
            public FakeKbReader(IReadOnlyList<KbObjectInfo> objs) => _objs = objs;
            public IReadOnlyList<KbObjectInfo> ReadAll() => _objs;
        }

        // Fake del progreso: junta los eventos para verificarlos.
        private sealed class CollectingProgress : IContextProgress
        {
            public List<ContextProgressEvent> Events { get; } = new List<ContextProgressEvent>();
            public void Report(ContextProgressEvent ev) => Events.Add(ev);
        }

        // Fake del lector de contenido: devuelve una estructura fija, sin GeneXus.
        private sealed class FakeContentReader : IObjectContentReader
        {
            private readonly FocusObjectContent _content;
            public FakeContentReader(FocusObjectContent content) => _content = content;
            public FocusObjectContent Read(string name, string type) => _content;
            public string ReadSdtStructure(string name) => null;
        }

        [Test]
        public void Build_ArmaContexto_PersisteSnapshot_YReportaProgreso()
        {
            var reader = new FakeKbReader(new[]
            {
                new KbObjectInfo("Customer", "Transaction", "Sales", new[] { "Country" }),
                new KbObjectInfo("Country",  "Transaction", "Sales")
            });
            var store = new ContextStore(_dir);
            var progress = new CollectingProgress();
            var svc = new ContextService(reader, store, progress);

            var result = svc.Build();

            Assert.That(result.Inventory.Select(i => i.Name), Is.EquivalentTo(new[] { "Customer", "Country" }));
            Assert.That(result.Manifest.CountByType["Transaction"], Is.EqualTo(2));
            Assert.That(result.Relations.ParentsOf("Country"), Is.EquivalentTo(new[] { "Customer" }));
            Assert.That(store.HasSnapshot(),  Is.True, "snapshot");
            Assert.That(store.HasManifest(),  Is.True, "manifest");
            Assert.That(store.HasInventory(), Is.True, "inventory");
            Assert.That(store.HasRelations(), Is.True, "relations");
            Assert.That(progress.Events.Last().Done, Is.True);
            Assert.That(progress.Events.Last().Phase, Is.EqualTo("done"));
        }

        [Test]
        public void BuildPromptContext_DetectaObjeto_YEnsamblaContexto()
        {
            var store = new ContextStore(_dir);
            var svc = new ContextService(new FakeKbReader(new[]
            {
                new KbObjectInfo("FacturaCliente", "Transaction", "Ventas", new[] { "Cliente" }),
                new KbObjectInfo("Cliente",        "Transaction", "Ventas")
            }), store);
            svc.Build();

            var ctx = svc.BuildPromptContext(
                "agregá un nivel a FacturaCliente",
                "formal",
                new[] { "get_source_part" },
                new[] { "set_part_content" });

            Assert.That(ctx.DetectedObject, Is.EqualTo("FacturaCliente"));
            Assert.That(ctx.Markdown, Does.Contain("FacturaCliente"));   // objeto en foco
            Assert.That(ctx.Markdown, Does.Contain("Cliente"));          // referencia 1er nivel
            Assert.That(ctx.Markdown, Does.Contain("JSON"));             // la ley
            Assert.That(ctx.Markdown, Does.Contain("formal"));           // el tono
            Assert.That(ctx.Markdown, Does.Contain("Herramientas de LECTURA: 1 disponible(s)"));  // conteo de tools, nunca nombres
            Assert.That(ctx.TotalBytes, Is.GreaterThan(0));             // metadata del envelope
            Assert.That(ctx.Sections.Any(s => s.Name == "objectContent" && s.Present), Is.True);
        }

        [Test]
        public void BuildPromptContext_ConContentReader_IncluyeEstructuraYParts()
        {
            var store = new ContextStore(_dir);
            var content = new FocusObjectContent(
                "Factura", "Transaction", "Ventas",
                new[]
                {
                    new FocusLevel("Factura", "Factura", new[]
                    {
                        new FocusAttribute("FacturaId", "Numeric(4)", true, false),
                        new FocusAttribute("ClienteId", "Numeric(4)", false, true, "Cliente")
                    })
                },
                new[] { new FocusPart("Rules", "parm(in:&x);") });

            var svc = new ContextService(new FakeKbReader(new[]
            {
                new KbObjectInfo("Factura", "Transaction", "Ventas", new[] { "Cliente" }),
                new KbObjectInfo("Cliente", "Transaction", "Ventas")
            }), store, null, new FakeContentReader(content));
            svc.Build();

            var ctx = svc.BuildPromptContext("modificá Factura", "", null, null);

            Assert.That(ctx.DetectedObject, Is.EqualTo("Factura"));
            Assert.That(ctx.Markdown, Does.Contain("Nivel «Factura»"));        // estructura
            Assert.That(ctx.Markdown, Does.Contain("FacturaId: Numeric(4) (PK)"));
            Assert.That(ctx.Markdown, Does.Contain("ClienteId: Numeric(4) (FK → Cliente)")); // destino FK
            Assert.That(ctx.Markdown, Does.Contain("Rules:"));                 // part
            Assert.That(ctx.Markdown, Does.Contain("Llama a (sale, 1er nivel): Cliente")); // padre/hijo
        }

        [Test]
        public void Refresh_DevuelveDiff_ContraElSnapshotGuardado()
        {
            var store = new ContextStore(_dir);
            // 1) build inicial con el estado viejo
            new ContextService(new FakeKbReader(new[]
            {
                new KbObjectInfo("Customer", "Transaction", "Sales", new[] { "Country" }),
                new KbObjectInfo("OldProc",  "Procedure",   "Sales")
            }), store).Build();

            // 2) refresh con un estado nuevo: Customer cambió refs, OldProc se fue, NewWeb apareció
            var diff = new ContextService(new FakeKbReader(new[]
            {
                new KbObjectInfo("Customer", "Transaction", "Sales", new[] { "Country", "City" }),
                new KbObjectInfo("NewWeb",   "WebPanel",    "Web")
            }), store).Refresh();

            Assert.That(diff.Added.Select(e => e.Name),    Is.EquivalentTo(new[] { "NewWeb" }));
            Assert.That(diff.Removed.Select(e => e.Name),  Is.EquivalentTo(new[] { "OldProc" }));
            Assert.That(diff.Modified.Select(e => e.Name), Is.EquivalentTo(new[] { "Customer" }));
            Assert.That(diff.HasChanges, Is.True);
        }

        // Falla A: el RAG y el SKILL del tipo de objeto deben llegar al contexto (leídos del disco real).
        [Test]
        public void BuildPromptContext_IncluyeRagYSkillDelTipo_DesdeElDisco()
        {
            var kdir = Path.Combine(_dir, "knowledge");
            Directory.CreateDirectory(Path.Combine(kdir, "rag"));
            Directory.CreateDirectory(Path.Combine(kdir, "skill"));
            File.WriteAllText(Path.Combine(kdir, "rag",   "genexus-webpanel-rag.md"),       "RAG_WEBPANEL_MARKER");
            File.WriteAllText(Path.Combine(kdir, "skill", "genexus-webpanel.md"),            "SKILL_WEBPANEL_MARKER");
            File.WriteAllText(Path.Combine(kdir, "rag",   "genexus-variable-rag.md"),        "RAG_VAR");
            File.WriteAllText(Path.Combine(kdir, "skill", "genexus-variable.md"),            "SKILL_VAR");
            File.WriteAllText(Path.Combine(kdir, "rag",   "genexus-best-practices-rag.md"),  "RAG_BP");
            File.WriteAllText(Path.Combine(kdir, "skill", "genexus-best-practices.md"),      "SKILL_BP");

            var store = new ContextStore(_dir);
            var svc = new ContextService(new FakeKbReader(new[]
            {
                new KbObjectInfo("Home", "WebPanel", "Web")
            }), store, null, null, kdir);
            svc.Build();

            var ctx = svc.BuildPromptContext("modificá el WebPanel Home", "", null, null);

            Assert.That(ctx.DetectedObject, Is.EqualTo("Home"));
            Assert.That(ctx.Markdown, Does.Contain("RAG_WEBPANEL_MARKER"),   "RAG del tipo");
            Assert.That(ctx.Markdown, Does.Contain("SKILL_WEBPANEL_MARKER"), "SKILL del tipo (Falla A)");
            Assert.That(ctx.Sections.Any(s => s.Name == "typeSkill" && s.Present), Is.True, "sección typeSkill presente");
        }

        // Falla B: get_context (camino Terminal, jsonActions:false) usa el MISMO envelope → también debe
        // traer el RAG y el skill del tipo, como promete su descripción.
        [Test]
        public void BuildPromptContext_ModoTerminal_TambienTraeRagYSkillDelTipo()
        {
            var kdir = Path.Combine(_dir, "knowledge");
            Directory.CreateDirectory(Path.Combine(kdir, "rag"));
            Directory.CreateDirectory(Path.Combine(kdir, "skill"));
            File.WriteAllText(Path.Combine(kdir, "rag",   "genexus-procedure-rag.md"), "RAG_PROC_MARKER");
            File.WriteAllText(Path.Combine(kdir, "skill", "genexus-procedure.md"),     "SKILL_PROC_MARKER");

            var store = new ContextStore(_dir);
            var svc = new ContextService(new FakeKbReader(new[]
            {
                new KbObjectInfo("CalcularTotal", "Procedure", "Ventas")
            }), store, null, null, kdir);
            svc.Build();

            // jsonActions:false = el modo que usa get_context / Terminal.
            var ctx = svc.BuildPromptContext("modificar el procedure CalcularTotal", "", null, null, jsonActions: false);

            Assert.That(ctx.DetectedObject, Is.EqualTo("CalcularTotal"));
            Assert.That(ctx.Markdown, Does.Contain("RAG_PROC_MARKER"),   "RAG del tipo (get_context)");
            Assert.That(ctx.Markdown, Does.Contain("SKILL_PROC_MARKER"), "SKILL del tipo (get_context, Falla B)");
        }

        // Falla D: la sección Historial debe llenarse cuando se le pasa historial reciente, y NO aparecer
        // (sección ausente) cuando no hay.
        [Test]
        public void BuildPromptContext_IncluyeHistorial_CuandoSeLePasa()
        {
            var store = new ContextStore(_dir);
            var svc = new ContextService(new FakeKbReader(new[]
            {
                new KbObjectInfo("Cliente", "Transaction", "Ventas")
            }), store);
            svc.Build();

            const string hist = "Usuario: hola\nAsistente: HISTORIAL_MARKER_RESPUESTA";

            var conHist = svc.BuildPromptContext("contá los objetos", "", null, null, jsonActions: true, recentHistory: hist);
            Assert.That(conHist.Markdown, Does.Contain("HISTORIAL_MARKER_RESPUESTA"), "el historial pasado debe aparecer");
            Assert.That(conHist.Sections.Any(s => s.Name == "history" && s.Present), Is.True, "sección history presente");

            var sinHist = svc.BuildPromptContext("contá los objetos", "", null, null, jsonActions: true, recentHistory: null);
            Assert.That(sinHist.Sections.Any(s => s.Name == "history" && s.Present), Is.False, "sin historial, sección ausente");
        }
    }
}
