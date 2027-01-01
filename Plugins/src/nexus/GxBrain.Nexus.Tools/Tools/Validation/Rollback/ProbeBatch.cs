using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GxBrain.Core.Models;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    public sealed class ProbeCase
    {
        public string Id { get; set; }
        public List<ToolCallEntry> Acciones { get; set; } = new List<ToolCallEntry>();
        public ProbeOptions Opciones { get; set; } = new ProbeOptions();
    }

    /// <summary>Una línea del archivo de resultados.</summary>
    public sealed class ProbeCaseRecord
    {
        public string Id { get; set; }
        public long Ms { get; set; }
        public ProbeReport Report { get; set; }
    }

    public sealed class ProbeBatchEnd
    {
        public bool Fin { get; set; } = true;
        public bool Bien { get; set; }
        public string Motivo { get; set; }
    }

    /// <summary>
    /// Lista de casos por bloques: foto rápida por caso y completa antes y después de cada bloque. Un caso
    /// solo se anota como bueno cuando la completa de su bloque pasa; si no pasa, el bloque se repite caso a
    /// caso con fotos completas. Se detiene ante la primera diferencia o lectura fallida.
    /// </summary>
    public sealed class ProbeBatch
    {
        private readonly IRollbackHost _host;
        private readonly Action<Action> _step;
        private readonly Action<object> _write;
        private readonly Func<bool> _stop;
        private readonly Action<string> _progress;

        /// <param name="step">Ejecuta un paso suelto (en el IDE: en el hilo de la interfaz, soltándolo entre pasos).</param>
        public ProbeBatch(IRollbackHost host, Action<Action> step, Action<object> write, Func<bool> stop,
            Action<string> progress)
        {
            _host = host;
            _step = step;
            _write = write;
            _stop = stop;
            _progress = progress;
        }

        public ProbeBatchEnd Run(IEnumerable<ProbeCase> cases, int blockSize)
        {
            var pending = cases.ToList();
            var end = RunBlocks(pending, Math.Max(1, blockSize));
            _write(end);
            return end;
        }

        private ProbeBatchEnd RunBlocks(List<ProbeCase> pending, int size)
        {
            var self = Baseline();
            if (self.Problems.Count > 0) return End(false, string.Join(" | ", self.Problems.Take(20)));

            int done = 0;
            for (int start = 0; start < pending.Count; start += size)
            {
                if (_stop()) return End(true, $"Cortado a pedido tras {done} caso(s).");
                var block = pending.Skip(start).Take(size).ToList();
                var head = new ProbeReport();
                object held = null;
                KbSnapshot full = null, database = null;
                _step(() =>
                {
                    if (!RollbackRunner.CanStart(_host, head) || !RollbackRunner.Cleanup(_host, head)) return;
                    held = _host.Hold(null);
                    full = _host.Photo(PhotoKind.Full, held);
                    database = _host.Photo(PhotoKind.Quick, null);
                    RollbackRunner.AddFailures(head, full);
                    RollbackRunner.AddFailures(head, database);
                });
                if (head.Problems.Count > 0) return End(false, string.Join(" | ", head.Problems.Take(20)));

                var records = new List<ProbeCaseRecord>();
                ProbeCaseRecord bad = null;
                foreach (var item in block)
                {
                    if (_stop()) break;
                    var record = One(item, () => RollbackRunner.RunQuick(_host, item.Acciones, item.Opciones, database));
                    _progress($"{done + records.Count + 1}/{pending.Count} {item.Id}: {(record.Report.Identical ? "igual" : "DISTINTA")} en {record.Ms} ms");
                    if (!record.Report.Identical) { bad = record; break; }
                    records.Add(record);
                }

                // Aun con un caso malo o cortado se comprueba lo ya corrido.
                var tail = new ProbeReport();
                var differences = new List<SnapshotDifference>();
                _step(() =>
                {
                    if (!RollbackRunner.CanStart(_host, tail) || !RollbackRunner.Cleanup(_host, tail)) return;
                    var after = _host.Photo(PhotoKind.Full, held);
                    RollbackRunner.AddFailures(tail, after);
                    differences = SnapshotComparer.Compare(full, after);
                });
                if (bad != null)
                {
                    _write(bad);
                    return End(false, $"El caso '{bad.Id}' no dejó la KB igual.");
                }
                if (differences.Count > 0 || tail.Problems.Count > 0)
                    return Repeat(block.Take(records.Count), differences, tail);

                foreach (var record in records) _write(record);
                done += records.Count;
                if (records.Count < block.Count) return End(true, $"Cortado a pedido tras {done} caso(s).");
            }
            return End(true, $"Terminado: {done} caso(s).");
        }

        private ProbeReport Baseline()
        {
            var report = new ProbeReport();
            _step(() => report = RollbackRunner.Run(_host, new List<ToolCallEntry>(), new ProbeOptions()));
            return report;
        }

        private ProbeBatchEnd Repeat(IEnumerable<ProbeCase> block, List<SnapshotDifference> differences, ProbeReport tail)
        {
            var summary = string.Join(", ", differences.Take(10).Select(d => $"{d.Section}:{d.Key} ({d.Kind})")
                .Concat(tail.Problems.Take(5)));
            _progress("La foto completa del bloque no pasa; se repite caso a caso: " + summary);
            int repeated = 0;
            foreach (var item in block)
            {
                if (_stop()) return End(true, $"Cortado a pedido mientras se repetía un bloque ({repeated} caso(s) repetidos): {summary}");
                var record = One(item, () => RollbackRunner.Run(_host, item.Acciones, item.Opciones));
                _write(record);
                repeated++;
                _progress($"repetición {repeated} {item.Id}: {(record.Report.Identical ? "igual" : "DISTINTA")} en {record.Ms} ms");
                if (!record.Report.Identical)
                    return End(false, $"El caso '{item.Id}' no dejó la KB igual (foto completa): {summary}");
            }
            return End(false, "La foto completa del bloque no pasa y no se reprodujo caso a caso: " + summary);
        }

        private ProbeCaseRecord One(ProbeCase item, Func<ProbeReport> run)
        {
            var record = new ProbeCaseRecord { Id = item.Id };
            var watch = Stopwatch.StartNew();
            _step(() => record.Report = run());
            record.Ms = watch.ElapsedMilliseconds;
            return record;
        }

        private static ProbeBatchEnd End(bool ok, string reason) => new ProbeBatchEnd { Bien = ok, Motivo = reason };
    }
}
