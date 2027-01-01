using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Tools.Tools.Validation.Rollback;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class RollbackProbeTests
    {
        // KB simulada: lo escrito dentro de la transacción desaparece al deshacer.
        private sealed class FakeHost : IRollbackHost
        {
            public List<string> Objects = new List<string> { "Base" };
            private int _depth;
            public int Depth
            {
                get => UnknownDepth || (UnknownAfter && Rollbacks > 0) ? -1 : _depth;
                set => _depth = value;
            }
            public int Begins, Rollbacks, Photos;
            public bool FailAction, ThrowAction, Leak, CommitAction, Persist, SelfChange, CleanupFails, UnknownDepth, UnknownAfter;
            public PhotoKind? FailureOn;
            public int Executions;
            public List<string> Written = new List<string>();
            public List<PhotoKind> Kinds = new List<PhotoKind>();
            private List<string> _saved;

            public void Begin() { Begins++; _saved = Objects.ToList(); Depth++; }

            public void RollbackTo(int baseline)
            {
                Rollbacks++;
                if (!Persist) Objects = _saved;
                Depth = baseline;
            }

            // Como el motor real: se detiene en la primera acción que falla o se bloquea.
            public ExecuteResult Execute(IList<ToolCallEntry> actions, Func<string> blockReason)
            {
                Executions++;
                var done = new List<string>();
                foreach (var action in actions)
                {
                    var error = blockReason() ?? (ThrowAction ? "falló" : FailAction ? "rechazada" : null);
                    if (error != null)
                        return new ExecuteResult { Success = false, ExecutedTools = done, FailedTool = action.Tool, Error = error };
                    Objects.Add(action.Tool);
                    Written.Add(action.Tool);
                    if (Leak) Depth++;
                    if (CommitAction) Depth--;
                    done.Add(action.Tool);
                }
                return new ExecuteResult { Success = true, ExecutedTools = done };
            }

            public object Hold(IList<ToolCallEntry> actions) => new object();

            public KbSnapshot Photo(PhotoKind kind, object held)
            {
                Kinds.Add(kind);
                var s = new KbSnapshot();
                foreach (var o in Objects) s.Add("objetos", o, "v1");
                if (SelfChange) s.Add("archivos", "log.txt", (++Photos).ToString());
                if (FailureOn == kind) s.Failures.Add("no se pudo leer la tabla X");
                // Daño que solo ve la foto completa (p. ej. un archivo) tras escribir "t-archivo".
                if (kind == PhotoKind.Full) s.Add("archivos", "a.ari", Written.Count(w => w == "t-archivo").ToString());
                return s;
            }

            public void Cleanup()
            {
                if (CleanupFails) throw new MissingMemberException("GenexusBLServices", "Normalization");
            }
        }

        private static List<ToolCallEntry> Actions(int n)
            => Enumerable.Range(0, n).Select(i => new ToolCallEntry { Tool = "t" + i }).ToList();

        private static ProbeReport Run(FakeHost host, int actions, ProbeOptions options = null)
            => RollbackRunner.Run(host, Actions(actions), options ?? new ProbeOptions());

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void SiempreDeshace_ConExitoErrorYExcepcion(bool fail, bool @throw)
        {
            var host = new FakeHost { FailAction = fail, ThrowAction = @throw };
            var report = Run(host, 2);
            Assert.That(host.Begins, Is.EqualTo(1));
            Assert.That(host.Rollbacks, Is.EqualTo(1));
            // El motor se detiene en la primera acción que falla.
            Assert.That(report.Actions.Count, Is.EqualTo(fail || @throw ? 1 : 2));
            Assert.That(report.Actions.All(a => a.Success), Is.EqualTo(!fail && !@throw));
            Assert.That(report.OpenTransactions, Is.EqualTo(0));
            Assert.That(report.Identical, Is.True);
        }

        [Test]
        public void CorteAMitad_Deshace()
        {
            var host = new FakeHost();
            var report = Run(host, 3, new ProbeOptions { StopAfter = 1 });
            Assert.That(report.Actions.Count, Is.EqualTo(1));
            Assert.That(host.Rollbacks, Is.EqualTo(1));
            Assert.That(report.Identical, Is.True);
        }

        [TestCase(0, 0)]
        [TestCase(2, 2)]
        [TestCase(3, 3)]
        public void ExcepcionProvocada_Deshace(int throwAfter, int applied)
        {
            var host = new FakeHost();
            var report = Run(host, 3, new ProbeOptions { ThrowAfter = throwAfter });
            Assert.That(report.Actions.Count, Is.EqualTo(applied));
            Assert.That(host.Rollbacks, Is.EqualTo(1));
            Assert.That(report.Warnings.Any(w => w.Contains("throwAfter")), Is.True);
            Assert.That(report.Identical, Is.True);
        }

        [Test]
        public void Repetir_DeshaceCadaVez()
        {
            var host = new FakeHost();
            var report = Run(host, 1, new ProbeOptions { Repeat = 3 });
            Assert.That(host.Rollbacks, Is.EqualTo(3));
            Assert.That(report.Iterations.Count, Is.EqualTo(3));
        }

        [Test]
        public void SinAcciones_NoAbreTransaccion_YDeclaraLoQueCambiaSolo()
        {
            var host = new FakeHost { SelfChange = true };
            var report = Run(host, 0);
            Assert.That(host.Begins, Is.EqualTo(0));
            Assert.That(report.ChangesByItself, Has.Count.EqualTo(1));
            Assert.That(report.Identical, Is.False);
        }

        [Test]
        public void LoQueCambiaSolo_SeExcluyeYSeNombra_LoQueQuedaEscritoNo()
        {
            var report = Run(new FakeHost { SelfChange = true, Persist = true }, 1);
            Assert.That(report.ChangesByItself.Single(), Does.Contain("log.txt"));
            Assert.That(report.Iterations[0].Differences.Single().Key, Is.EqualTo("t0"));
            Assert.That(report.Identical, Is.False);
        }

        [Test]
        public void TransaccionAnidadaSinCerrar_SeDeclara_YQuedaEnCero()
        {
            var report = Run(new FakeHost { Leak = true }, 1);
            Assert.That(report.Problems.Single(), Does.Contain("anidada"));
            Assert.That(report.OpenTransactions, Is.EqualTo(0));
        }

        [Test]
        public void ToolQueCierraLaTransaccion_DetieneYSeDeclara()
        {
            var report = Run(new FakeHost { CommitAction = true }, 3);
            // La primera corre; la segunda ya no se ejecuta.
            Assert.That(report.Actions.Select(a => a.Success), Is.EqualTo(new[] { true, false }));
            Assert.That(report.Identical, Is.False);
            Assert.That(report.Problems.Single(), Does.Contain("cerró"));
        }

        [Test]
        public void ConTransaccionPreviaAbierta_NoSeEjecuta()
        {
            var host = new FakeHost { Depth = 1 };
            var report = Run(host, 1);
            Assert.That(host.Begins, Is.EqualTo(0));
            Assert.That(report.Problems, Is.Not.Empty);
        }

        [Test]
        public void Comparacion_AgregadoQuitadoCambiado()
        {
            var a = new KbSnapshot();
            var b = new KbSnapshot();
            a.Add("s", "quitado", "1");
            a.Add("s", "cambiado", "1");
            a.Add("s", "igual", "1");
            b.Add("s", "cambiado", "2");
            b.Add("s", "igual", "1");
            b.Add("s", "agregado", "1");
            var d = SnapshotComparer.Compare(a, b).Select(x => x.Key + ":" + x.Kind);
            Assert.That(d, Is.EquivalentTo(new[] { "agregado:agregado", "cambiado:cambiado", "quitado:quitado" }));
        }

        [Test]
        public void ArchivosDeGxBrain_SeSeparan()
        {
            Assert.That(KbFilesSnapshot.IsGxBrainFile(@"Env\web\GxBrain\logs\a.log"), Is.True);
            Assert.That(KbFilesSnapshot.IsGxBrainFile(@"Env\web\.mcp.json"), Is.True);
            Assert.That(KbFilesSnapshot.IsGxBrainFile(@"Env\web\a.cs"), Is.False);
        }

        [Test]
        public void SoloLectura_SeNiega()
            => Assert.That(ReadOnlyToolPolicy.Check(ProbeRollbackTool.ToolName, new Dictionary<string, object>()), Is.Not.Null);

        [Test]
        public void SinArchivoDePermiso_NoCorre()
        {
            var tool = new ProbeRollbackTool(_ => null, work => throw new AssertionException("no debía llegar a la KB"),
                (_, actions, block) => null);
            var session = new SessionContext(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), "Data Source=test");
            var result = tool.Execute(session, new Dictionary<string, object>());
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain(ProbeRollbackTool.PermissionFile));
        }

        // ── Lo que no se pudo comprobar es FALLO ──────────────────────────────

        [Test]
        public void ConteoDesconocidoAntes_NoSeEjecutaYNoEsIdentica()
        {
            var host = new FakeHost { UnknownDepth = true };
            var report = Run(host, 1);
            Assert.That(host.Begins, Is.EqualTo(0));
            Assert.That(report.Identical, Is.False);
        }

        [Test]
        public void ConteoDesconocidoTrasDeshacer_NoTomaFotoYNoEsIdentica()
        {
            var host = new FakeHost { UnknownAfter = true };
            var report = Run(host, 1);
            Assert.That(host.Kinds, Has.Count.EqualTo(2));
            Assert.That(report.Identical, Is.False);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void LecturaFallida_NoEsIdentica(int actions)
        {
            var report = Run(new FakeHost { FailureOn = PhotoKind.Full }, actions);
            Assert.That(report.Problems, Has.Some.Contains("tabla X"));
            Assert.That(report.Identical, Is.False);
        }

        [Test]
        public void LimpiezaQueNoSeEncuentra_NoEsIdentica()
        {
            var report = Run(new FakeHost { CleanupFails = true }, 1);
            Assert.That(report.Identical, Is.False);
            Assert.That(report.Problems, Has.Some.Contains("cachés"));
        }

        [Test]
        public void Reflexion_QueNoEncuentraElMiembro_Lanza()
        {
            Assert.Throws<MissingMemberException>(() => MemoryDigest.Member(new object(), "noExiste"));
            Assert.Throws<MissingMemberException>(() => MemoryDigest.StaticMember(typeof(string), "noExiste"));
        }

        [Test]
        public void Memorias_DetectanEntradaNuevaYCambio()
        {
            var map = new Dictionary<int, List<int>> { { 1, new List<int>() } };
            var before = new KbSnapshot();
            MemoryDigest.AddDictionary(before, "memorias", "m", map);
            map[1].Add(5);
            map[2] = null;
            var after = new KbSnapshot();
            MemoryDigest.AddDictionary(after, "memorias", "m", map);
            Assert.That(SnapshotComparer.Compare(before, after).Select(d => d.Key), Is.EquivalentTo(new[] { "m", "m[1]", "m[2]" }));
        }

        [Test]
        public void RegistrosPropios_NoCuentan_OtrosArchivosDeGxBrainSi()
        {
            Assert.That(KbFilesSnapshot.IsOwnLog(@"E\web\GxBrain\logs\a.log"), Is.True);
            Assert.That(KbFilesSnapshot.IsOwnLog(@"E\web\GxBrain\probe-lote.json.resultados.jsonl"), Is.True);
            Assert.That(KbFilesSnapshot.IsOwnLog(@"E\web\GxBrain\context\kb-inventory.json"), Is.True);
            Assert.That(KbFilesSnapshot.IsOwnLog(@"E\web\GxBrain\papelera\x.xpz"), Is.False, "la papelera sí se compara");
            Assert.That(KbFilesSnapshot.IsOwnLog(@"E\web\GxBrain\diseño.css"), Is.False);
            Assert.That(KbFilesSnapshot.IsOwnLog(@"E\web\a.log"), Is.False);
        }

        [Test]
        public void SumaRapida_SumaLasFilasYMideLoQueBinaryChecksumIgnora()
        {
            var sql = KbDatabaseQuery.Checksum("[dbo].[T]", new[]
            {
                new KeyValuePair<string, string>("a", "int"), new KeyValuePair<string, string>("b]", "ntext")
            });
            Assert.That(sql, Does.Contain("COUNT_BIG(*)").And.Contain("CHECKSUM_AGG(BINARY_CHECKSUM(*))")
                .And.Contain("SUM(CAST(BINARY_CHECKSUM(*) AS bigint))").And.Contain("DATALENGTH([b]]])"));
            Assert.That(sql, Does.Not.Contain("DATALENGTH([a])").And.Not.Contain("HASHBYTES"));
            Assert.That(KbDatabaseQuery.Checksum("[dbo].[T]", new[] { new KeyValuePair<string, string>("x", "xml") }),
                Does.Not.Contain("BINARY_CHECKSUM"), "sin columnas comparables SQL Server da error");
        }

        [Test]
        public void NombresDelCaso_SalenDeTodosLosParametros()
        {
            var names = new HashSet<string>();
            CaseNames.Collect(JObject.Parse("{\"a\":\"X\",\"b\":[{\"c\":\"Y\"}],\"d\":3}"), names);
            Assert.That(names, Is.EquivalentTo(new[] { "X", "Y" }));
        }

        // ── Modo por lote ─────────────────────────────────────────────────────

        private static ProbeBatchEnd Batch(FakeHost host, List<object> written, int block, Func<bool> stop, params string[] tools)
        {
            var cases = tools.Select((t, i) => new ProbeCase
            {
                Id = "c" + i,
                Acciones = new List<ToolCallEntry> { new ToolCallEntry { Tool = t } }
            });
            return new ProbeBatch(host, a => a(), written.Add, stop ?? (() => false), _ => { }).Run(cases, block);
        }

        private static List<string> Good(List<object> written)
            => written.OfType<ProbeCaseRecord>().Where(r => r.Report.Identical).Select(r => r.Id).ToList();

        [Test]
        public void Lote_FotoRapidaPorCaso_CompletaPorBloque()
        {
            var host = new FakeHost();
            var written = new List<object>();
            var end = Batch(host, written, 2, null, "a", "b", "c");
            Assert.That(end.Bien, Is.True);
            Assert.That(Good(written), Is.EqualTo(new[] { "c0", "c1", "c2" }));
            Assert.That(host.Kinds.Count(k => k == PhotoKind.Quick), Is.EqualTo(5)); // 2 de bloque + 3 casos
        }

        [Test]
        public void Lote_DanoQueSoloVeLaCompleta_RepiteElBloqueYDiceCual()
        {
            var host = new FakeHost();
            // La marca se pone al aplicar: la primera completa del bloque es limpia y la última no.
            var written = new List<object>();
            var end = Batch(host, written, 5, null, "a", "t-archivo", "c");
            Assert.That(end.Bien, Is.False);
            Assert.That(end.Motivo, Does.Contain("'c1'"));
            Assert.That(Good(written), Is.EqualTo(new[] { "c0" }));
        }

        [Test]
        public void Lote_SeCortaEnElPrimerCasoDistinto()
        {
            var host = new FakeHost { Persist = true };
            var written = new List<object>();
            var end = Batch(host, written, 5, null, "a", "b");
            Assert.That(end.Bien, Is.False);
            Assert.That(host.Executions, Is.EqualTo(1));
            Assert.That(Good(written), Is.Empty);
        }

        [Test]
        public void Lote_SeCortaAPedido()
        {
            var host = new FakeHost();
            var written = new List<object>();
            Batch(host, written, 2, () => host.Executions >= 1, "a", "b", "c");
            Assert.That(Good(written), Is.EqualTo(new[] { "c0" }));
        }

        [Test]
        public void Lote_Retomar_SaltaLosBuenos()
        {
            var pending = ProbeBatchJob.Pending("[{\"id\":\"a\"},{\"id\":\"b\"},{\"id\":\"c\"}]", new[]
            {
                "{\"Id\":\"a\",\"Report\":{\"Identical\":true}}", "{\"Id\":\"b\",\"Report\":{\"Identical\":false}}", "{\"Id\":\"c"
            });
            Assert.That(pending.Select(c => c.Id), Is.EqualTo(new[] { "b", "c" }));
        }
    }
}
