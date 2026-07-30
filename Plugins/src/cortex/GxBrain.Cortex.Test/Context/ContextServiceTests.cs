using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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

        // Fake del lector de KB mutable: permite cambiar los objetos que devuelve ReadAll() entre
        // llamadas, para simular un restore/borrado externo detectado en un Refresh() posterior sobre
        // la MISMA instancia de ContextService (no una instancia nueva).
        private sealed class MutableFakeKbReader : IKbReader
        {
            public IReadOnlyList<KbObjectInfo> Objs { get; set; }
            public IReadOnlyList<KbObjectInfo> ReadAll() => Objs;
        }

        // Fake del lector de contenido que simula "consultado pero sin resultado" (objeto ausente por
        // borrado/restore, o no verificable) — siempre devuelve null.
        private sealed class NullContentReader : IObjectContentReader
        {
            public FocusObjectContent Read(string name, string type) => null;
            public string ReadSdtStructure(string name) => null;
        }

        // Fake del lector de KB con demora artificial en ReadAll(), para forzar que dos Refresh()
        // lanzados en paralelo se solapen en el tiempo (stress del lock).
        private sealed class SlowFakeKbReader : IKbReader
        {
            private readonly IReadOnlyList<KbObjectInfo> _objs;
            private readonly int _delayMs;
            public SlowFakeKbReader(IReadOnlyList<KbObjectInfo> objs, int delayMs) { _objs = objs; _delayMs = delayMs; }
            public IReadOnlyList<KbObjectInfo> ReadAll() { Thread.Sleep(_delayMs); return _objs; }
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

        // FIX-1: Refresh() debe reconstruir y REASIGNAR _last (no solo el snapshot en disco). Antes del
        // fix, BuildPromptContext seguía detectando contra el inventario congelado de Build().
        [Test]
        public void Refresh_ReasignaLast_ObjetoBorradoDejaDeDetectarse_ObjetoNuevoSeDetecta()
        {
            var store = new ContextStore(_dir);
            var reader = new MutableFakeKbReader
            {
                Objs = new[]
                {
                    new KbObjectInfo("Customer", "Transaction", "Sales"),
                    new KbObjectInfo("OldProc",  "Procedure",   "Sales")
                }
            };
            var svc = new ContextService(reader, store);
            svc.Build();

            // Antes del refresh: OldProc se detecta, NewWeb no (todavía no existe en el inventario).
            Assert.That(svc.BuildPromptContext("modificá OldProc", "", null, null).DetectedObject, Is.EqualTo("OldProc"));
            Assert.That(svc.BuildPromptContext("modificá NewWeb", "", null, null).DetectedObject, Is.Null);

            // Simula un restore: OldProc ya no existe en la KB, NewWeb aparece.
            reader.Objs = new[]
            {
                new KbObjectInfo("Customer", "Transaction", "Sales"),
                new KbObjectInfo("NewWeb",   "WebPanel",    "Web")
            };
            svc.Refresh();

            Assert.That(svc.BuildPromptContext("modificá OldProc", "", null, null).DetectedObject, Is.Null,
                "OldProc fue borrado (restore); no debe seguir detectándose como objeto en foco");
            Assert.That(svc.BuildPromptContext("modificá NewWeb", "", null, null).DetectedObject, Is.EqualTo("NewWeb"),
                "NewWeb es nuevo tras el refresh; debe detectarse");
        }

        // FIX-2: si el content reader FUE consultado (objeto detectado en el inventario, con tipo) y
        // devolvió null (borrado/restore, o no verificable), NO se debe afirmar "Objeto en foco: X".
        // La detección también se anula para no arrastrar RAG/skill del tipo de un objeto no confirmado.
        [Test]
        public void BuildPromptContext_ContentReaderConsultadoYNull_SuprimeFoco()
        {
            var store = new ContextStore(_dir);
            var svc = new ContextService(new FakeKbReader(new[]
            {
                new KbObjectInfo("AuditoriaSeguridad", "Transaction", "Seguridad")
            }), store, null, new NullContentReader());
            svc.Build();

            var ctx = svc.BuildPromptContext("modificá AuditoriaSeguridad", "", null, null);

            Assert.That(ctx.DetectedObject, Is.Null,
                "el lector fue consultado y no devolvió contenido: la detección se anula");
            Assert.That(ctx.Markdown, Does.Not.Contain("Objeto en foco: AuditoriaSeguridad"),
                "no debe afirmar el foco de un objeto que el lector en vivo no pudo confirmar");
        }

        // FIX-2 (caso contrario): sin content reader, el respaldo plano de siempre se mantiene intacto
        // (el lector NUNCA fue consultado, no hay señal sobre existencia real).
        [Test]
        public void BuildPromptContext_SinContentReader_MantieneRespaldoPlano()
        {
            var store = new ContextStore(_dir);
            var svc = new ContextService(new FakeKbReader(new[]
            {
                new KbObjectInfo("Cliente", "Transaction", "Ventas", new[] { "Pais" }),
                new KbObjectInfo("Pais",    "Transaction", "Ventas")
            }), store);
            svc.Build();

            var ctx = svc.BuildPromptContext("modificá Cliente", "", null, null);

            Assert.That(ctx.DetectedObject, Is.EqualTo("Cliente"));
            Assert.That(ctx.Markdown, Does.Contain("Objeto en foco: Cliente"));
        }

        // FIX-1 (concurrencia): dos Refresh() lanzados en paralelo sobre la MISMA instancia no deben
        // corromper los 4 archivos del store. Uno ejecuta ReadAll+Save; el otro (lock ya tomado)
        // retorna un diff vacío sin escribir. _last siempre queda completo (nunca a medias).
        [Test]
        public void Refresh_Concurrente_NoCorrompeElStore_YDejaLastCompleto()
        {
            var store = new ContextStore(_dir);
            new ContextService(new FakeKbReader(new[]
            {
                new KbObjectInfo("Customer", "Transaction", "Sales")
            }), store).Build();

            var reader = new SlowFakeKbReader(new[]
            {
                new KbObjectInfo("Customer", "Transaction", "Sales"),
                new KbObjectInfo("NewWeb",   "WebPanel",    "Web")
            }, delayMs: 200);
            var svc = new ContextService(reader, store);

            ContextDiffResult diffA = null, diffB = null;
            var tA = Task.Run(() => diffA = svc.Refresh());
            var tB = Task.Run(() => diffB = svc.Refresh());
            Task.WaitAll(tA, tB);

            // Uno de los dos hizo el trabajo real (HasChanges); el otro, con el lock ya tomado, debe
            // haber devuelto el diff vacío (HasChanges == false). Nunca los dos con cambios reales
            // (eso indicaría que ambos ejecutaron ReadAll+Save sin exclusión mutua).
            var conCambios = new[] { diffA, diffB }.Count(d => d.HasChanges);
            Assert.That(conCambios, Is.LessThanOrEqualTo(1),
                "a lo sumo un Refresh concurrente debe ejecutar el trabajo real; el otro debe saltearse");

            // Los 4 archivos deben ser JSON válido y legible tras la carrera (sin sharing violation ni
            // truncamiento). LoadSnapshot no debe tirar excepción.
            Assert.That(store.HasSnapshot(),  Is.True);
            Assert.That(store.HasManifest(),  Is.True);
            Assert.That(store.HasInventory(), Is.True);
            Assert.That(store.HasRelations(), Is.True);
            Assert.DoesNotThrow(() => store.LoadSnapshot());

            // _last (referencia expuesta vía BuildPromptContext) debe quedar completo: el objeto nuevo
            // detectable, nunca un estado a medias.
            var ctx = svc.BuildPromptContext("modificá NewWeb", "", null, null);
            Assert.That(ctx.DetectedObject, Is.EqualTo("NewWeb"));
        }

        // FIX-3: EnsureFresh dentro del throttle no debe releer la KB (dedup del mismo mensaje, ej.
        // "/refresh" seguido de más texto en el mismo turno).
        [Test]
        public void EnsureFresh_DentroDelThrottle_NoReleeLaKb()
        {
            var store = new ContextStore(_dir);
            var reader = new MutableFakeKbReader
            {
                Objs = new[] { new KbObjectInfo("Customer", "Transaction", "Sales") }
            };
            var svc = new ContextService(reader, store);
            svc.Build(); // fija _lastRefreshUtc = ahora

            reader.Objs = new[] { new KbObjectInfo("NewWeb", "WebPanel", "Web") }; // cambia la KB "real"
            var result = svc.EnsureFresh(throttleSeconds: 60); // throttle amplio: no debe pasar

            Assert.That(result, Is.Null, "dentro del throttle, EnsureFresh no debe ejecutar Refresh");
            Assert.That(svc.BuildPromptContext("modificá NewWeb", "", null, null).DetectedObject, Is.Null,
                "no se refrescó: el inventario sigue siendo el de Build()");
        }

        // FIX-3: EnsureFresh fuera del throttle sí debe refrescar (y por lo tanto reasignar _last, FIX-1).
        [Test]
        public void EnsureFresh_FueraDelThrottle_Refresca()
        {
            var store = new ContextStore(_dir);
            var reader = new MutableFakeKbReader
            {
                Objs = new[] { new KbObjectInfo("Customer", "Transaction", "Sales") }
            };
            var svc = new ContextService(reader, store);
            svc.Build();

            reader.Objs = new[] { new KbObjectInfo("NewWeb", "WebPanel", "Web") };
            var result = svc.EnsureFresh(throttleSeconds: 0); // throttle 0: siempre pasa

            Assert.That(result, Is.Not.Null);
            Assert.That(svc.BuildPromptContext("modificá NewWeb", "", null, null).DetectedObject, Is.EqualTo("NewWeb"));
        }
    }
}
