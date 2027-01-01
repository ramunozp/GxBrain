using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.CodeHunks;
using GxBrain.Core.Models;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class CodeHunkApplierTests
    {
        // ── insert_after: caso principal (bug real 2026-07-21, revisor-foreach-defined-by) ──────

        [Test]
        public void InsertAfter_AgregaSoloLaLineaNueva_SinTocarElResto()
        {
            var original =
                "For Each AsignacionViaje\n" +
                "    Where AsignacionViajeId = &pAsignacionViajeId\n" +
                "    &vPeso = PesoKg\n" +
                "EndFor";

            var hunks = new List<CodeHunk>
            {
                new CodeHunk
                {
                    Op = HunkOperation.InsertAfter,
                    Anchor = "    Where AsignacionViajeId = &pAsignacionViajeId",
                    Content = "defined by AsignacionViajeId"
                }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "revisor-foreach-defined-by", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            Assert.That(result, Does.Contain("For Each AsignacionViaje"));
            Assert.That(result, Does.Contain("    Where AsignacionViajeId = &pAsignacionViajeId"));
            Assert.That(result, Does.Contain("    &vPeso = PesoKg"));
            // Contenido de una sola línea → formato condensado al lado del código (pedido explícito
            // del usuario, 2026-07-22), no la línea de tag + línea de código por separado.
            AssertLineCount(result, "    // defined by AsignacionViajeId /* GxBrain Agente: revisor-foreach-defined-by — sugerencia automática, agregar */", 1);

            // No duplica el archivo entero: cada línea original aparece UNA sola vez.
            AssertLineCount(result, "For Each AsignacionViaje", 1);
            AssertLineCount(result, "    &vPeso = PesoKg", 1);
        }

        // ── insert_before ─────────────────────────────────────────────────────────────────────

        [Test]
        public void InsertBefore_AgregaAntesDelAncla()
        {
            var original = "&vTotal = 0\n&vCapacidad = 1000";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertBefore, Anchor = "&vCapacidad = 1000", Content = "&vAlertaPeso = False" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            var lines = result.Replace("\r\n", "\n").Split('\n');
            var alertaIdx = System.Array.FindIndex(lines, l => l.Contains("&vAlertaPeso"));
            var capacidadIdx = System.Array.FindIndex(lines, l => l == "&vCapacidad = 1000");
            Assert.That(alertaIdx, Is.LessThan(capacidadIdx));
        }

        // ── replace: nunca toca la línea activa ──────────────────────────────────────────────

        [Test]
        public void Replace_DejaLineaOriginalActivaIntacta_YAgregaPropuestaComentada()
        {
            var original = "&vEstado = 'Rechazado'";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.Replace, Anchor = "&vEstado = 'Rechazado'", Content = "&vEstado = 'Rechazado: excede capacidad'" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            Assert.That(result, Does.Contain("&vEstado = 'Rechazado'\n").Or.Contain("&vEstado = 'Rechazado'\r\n"));
            Assert.That(result, Does.Contain("// &vEstado = 'Rechazado: excede capacidad'"));
            AssertLineCount(result, "&vEstado = 'Rechazado'", 1); // la línea activa original no se duplica sin comentar
        }

        // ── delete: nunca borra código activo, solo lo marca ─────────────────────────────────

        [Test]
        public void Delete_DejaLineaActivaIntacta_YAgregaNotaDeSugerencia()
        {
            var original = "&vLogTemporal = 'debug'";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.Delete, Anchor = "&vLogTemporal = 'debug'" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            Assert.That(result, Does.Contain("&vLogTemporal = 'debug'"));
            Assert.That(result, Does.Contain("eliminar"));
        }

        // ── varios hunks combinados en un mismo Part (agregar + reemplazar + eliminar) ───────

        [Test]
        public void MultipleHunks_SeAplicanTodosEnUnaSolaPasada()
        {
            var original =
                "&vTotal = 0\n" +
                "&vCapacidad = 1000\n" +
                "\n" +
                "&vEstado = 'Rechazado'\n" +
                "&vLogTemporal = 'debug'";

            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertBefore, Anchor = "&vCapacidad = 1000", Content = "&vAlertaPeso = False" },
                new CodeHunk { Op = HunkOperation.Replace, Anchor = "&vEstado = 'Rechazado'", Content = "&vEstado = 'Rechazado: detalle'" },
                new CodeHunk { Op = HunkOperation.Delete, Anchor = "&vLogTemporal = 'debug'" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            AssertLineCount(result, "&vTotal = 0", 1);
            AssertLineCount(result, "&vCapacidad = 1000", 1);
            Assert.That(result, Does.Contain("&vAlertaPeso = False"));
            Assert.That(result, Does.Contain("&vEstado = 'Rechazado: detalle'"));
        }

        // ── anchor inexistente: se rechaza, no se inserta a ciegas ───────────────────────────

        [Test]
        public void Anchor_NoEncontrado_RechazaYNoModificaNada()
        {
            var original = "&vTotal = 0";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "esta linea no existe", Content = "algo" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(result, Is.Null);
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0].Reason, Does.Contain("no se encontró"));
        }

        // ── anchor ambiguo (aparece más de una vez): se rechaza ──────────────────────────────

        [Test]
        public void Anchor_Ambiguo_Rechaza()
        {
            var original = "&vX = 1\n&vX = 1\n&vY = 2";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "&vX = 1", Content = "algo" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(result, Is.Null);
            Assert.That(errors[0].Reason, Does.Contain("ambiguo"));
        }

        // ── todo o nada: si un hunk falla, no se aplica NINGUNO ──────────────────────────────

        [Test]
        public void UnHunkFalla_NoAplicaNingunoDeLosDemas()
        {
            var original = "&vTotal = 0\n&vCapacidad = 1000";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "&vTotal = 0", Content = "// esto no debería aplicarse" },
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "no existe", Content = "algo" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(result, Is.Null);
            Assert.That(errors, Has.Count.EqualTo(1));
        }

        // ── hunks superpuestos: se rechazan ──────────────────────────────────────────────────

        [Test]
        public void HunksSuperpuestos_Rechaza()
        {
            var original = "linea1\nlinea2\nlinea3";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.Replace, Anchor = "linea1\nlinea2", Content = "x" },
                new CodeHunk { Op = HunkOperation.Replace, Anchor = "linea2\nlinea3", Content = "y" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(result, Is.Null);
            Assert.That(errors[0].Reason, Does.Contain("superpone"));
        }

        // ── anchor multi-línea ────────────────────────────────────────────────────────────────

        [Test]
        public void AnchorMultilinea_Matchea()
        {
            var original = "If &vPeso > &vCapacidad\n    &vEstado = 'Rechazado'\nEndIf";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk
                {
                    Op = HunkOperation.InsertAfter,
                    Anchor = "If &vPeso > &vCapacidad\n    &vEstado = 'Rechazado'",
                    Content = "&vRequiereInspeccion = True"
                }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            Assert.That(result, Does.Contain("&vRequiereInspeccion = True"));
        }

        // ── dedupe por contenido, sin importar el agente (bug real 2026-07-21: tres agentes con ──
        // ── nombres distintos —"revisor-foreach-defined-by", "agent-defined-by",                ──
        // ── "agente-defined-by"— apilaron la MISMA sugerencia tres veces) ────────────────────────

        [Test]
        public void OtroAgenteYaPropusoLoMismo_NoApilaOtraCopia()
        {
            var original =
                "for each order Cantidad\n" +
                "// defined by Cantidad /* GxBrain Agente: agent-defined-by — sugerencia automática, agregar */\n" +
                "    &Cantidad += Cantidad\n" +
                "endfor";

            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "for each order Cantidad", Content = "defined by Cantidad" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "revisor-foreach-defined-by", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            Assert.That(duplicateCount, Is.EqualTo(1));
            AssertLineCount(result, "// defined by Cantidad /* GxBrain Agente: agent-defined-by — sugerencia automática, agregar */", 1); // sigue habiendo UNA sola copia, no dos
            AssertLineCount(result, "for each order Cantidad", 1);
        }

        [Test]
        public void ReplaceYaPropuestoPorOtroAgente_NoApilaOtraCopia()
        {
            var original =
                "&vEstado = 'Rechazado'\n" +
                "// &vEstado = 'Rechazado: detalle' /* GxBrain Agente: agente-x — sugerencia automática, reemplazar la línea/bloque anterior por */";

            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.Replace, Anchor = "&vEstado = 'Rechazado'", Content = "&vEstado = 'Rechazado: detalle'" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-y", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            Assert.That(duplicateCount, Is.EqualTo(1));
            AssertLineCount(result, "// &vEstado = 'Rechazado: detalle' /* GxBrain Agente: agente-x — sugerencia automática, reemplazar la línea/bloque anterior por */", 1);
        }

        [Test]
        public void DeleteYaPropuestoPorOtroAgente_NoApilaOtraCopia()
        {
            var original =
                "&vLogTemporal = 'debug'\n" +
                "// GxBrain Agente: agente-x — sugerencia automática, eliminar la línea/bloque anterior (no se usa):";

            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.Delete, Anchor = "&vLogTemporal = 'debug'" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-y", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            Assert.That(duplicateCount, Is.EqualTo(1));
            AssertLineCount(result, "// GxBrain Agente: agente-x — sugerencia automática, eliminar la línea/bloque anterior (no se usa):", 1);
        }

        [Test]
        public void ContenidoDistinto_NoSeConsideraDuplicado()
        {
            var original =
                "for each order Cantidad\n" +
                "// defined by OtroAtributo /* GxBrain Agente: agent-defined-by — sugerencia automática, agregar */\n" +
                "    &Cantidad += Cantidad\n" +
                "endfor";

            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "for each order Cantidad", Content = "defined by Cantidad" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "revisor-foreach-defined-by", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            Assert.That(duplicateCount, Is.EqualTo(0));
            Assert.That(result, Does.Contain("// defined by Cantidad"));
            Assert.That(result, Does.Contain("// defined by OtroAtributo")); // la sugerencia previa (distinta) no se toca
        }

        // ── indentación del comentario == indentación del ancla (bug real, reportado 2026-07-22: ──
        // ── el código estaba indentado y el comentario salía pegado a la columna 0) ───────────────

        [Test]
        public void InsertAfter_ElComentarioQuedaConLaMismaIndentacionQueElAncla()
        {
            var original =
                "For Each AsignacionViaje\n" +
                "    Where AsignacionViajeId = &pAsignacionViajeId\n" +
                "    &vPeso = PesoKg\n" +
                "EndFor";

            var hunks = new List<CodeHunk>
            {
                new CodeHunk
                {
                    Op = HunkOperation.InsertAfter,
                    Anchor = "    Where AsignacionViajeId = &pAsignacionViajeId",
                    Content = "defined by AsignacionViajeId"
                }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            AssertLineCount(result, "    // defined by AsignacionViajeId /* GxBrain Agente: agente-x — sugerencia automática, agregar */", 1);
        }

        [Test]
        public void InsertBefore_ElComentarioQuedaConLaMismaIndentacionQueElAncla()
        {
            var original = "If &vPeso > &vCapacidad\n    &vEstado = 'Rechazado'\nEndIf";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertBefore, Anchor = "    &vEstado = 'Rechazado'", Content = "&vAlertaPeso = True" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            AssertLineCount(result, "    // &vAlertaPeso = True /* GxBrain Agente: agente-x — sugerencia automática, agregar */", 1);
        }

        [Test]
        public void SinIndentacion_ElComentarioTampocoQuedaIndentado()
        {
            var original = "&vTotal = 0";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "&vTotal = 0", Content = "&vOtro = 1" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            AssertLineCount(result, "// &vOtro = 1 /* GxBrain Agente: agente-x — sugerencia automática, agregar */", 1);
        }

        // ── formato condensado (una línea) vs formato de bloque (2+ líneas) ──────────────────────
        // ── pedido explícito del usuario (2026-07-22) ────────────────────────────────────────────

        [Test]
        public void ContenidoDeUnaLinea_QuedaCondensadoAlLadoDelCodigo()
        {
            var original = "&vTotal = 0";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "&vTotal = 0", Content = "defined by AsignacionViajeId" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            // Una sola línea comentada, no dos (tag aparte + contenido aparte).
            AssertLineCount(result, "// defined by AsignacionViajeId /* GxBrain Agente: agente-x — sugerencia automática, agregar */", 1);
            var lineCount = result.Replace("\r\n", "\n").Split('\n').Count(l => l.TrimStart().StartsWith("//"));
            Assert.That(lineCount, Is.EqualTo(1));
        }

        [Test]
        public void ContenidoDeVariasLineas_MantieneElFormatoDeBloque()
        {
            var original = "&vTotal = 0";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk
                {
                    Op = HunkOperation.InsertAfter,
                    Anchor = "&vTotal = 0",
                    Content = "&vX = 1\n&vY = 2"
                }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            AssertLineCount(result, "// GxBrain Agente: agente-x — sugerencia automática, agregar:", 1);
            AssertLineCount(result, "// &vX = 1", 1);
            AssertLineCount(result, "// &vY = 2", 1);
        }

        // ── part vacía: el anchor deja de ser obligatorio para insert_after/insert_before ───────
        // ── (corrida 2026-07-23_172456_rediseno-suggest-code-hunks — caso real reproducido:      ──
        // ── agente "inyector-aislamiento-tenant" contra RulesPart vacío de TarjetaCliente) ───────

        [Test]
        public void PartVacia_InsertAfter_ConAnchorVacio_InsertaComentadoDesdeColumnaCero()
        {
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "", Content = "defined by EmpresaId" }
            };

            var result = CodeHunkApplier.Apply("", hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            Assert.That(duplicateCount, Is.EqualTo(0));
            AssertLineCount(result, "// defined by EmpresaId /* GxBrain Agente: agente-x — sugerencia automática, agregar */", 1);
        }

        [Test]
        public void PartVacia_InsertBefore_ConAnchorNull_InsertaIgual()
        {
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertBefore, Anchor = null, Content = "defined by EmpresaId" }
            };

            var result = CodeHunkApplier.Apply(null, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            Assert.That(duplicateCount, Is.EqualTo(0));
            AssertLineCount(result, "// defined by EmpresaId /* GxBrain Agente: agente-x — sugerencia automática, agregar */", 1);
        }

        [Test]
        public void PartVacia_InsertConAnchorNoVacio_SeInsertaIgual_AnchorIgnorado()
        {
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "esto no existe en ningun lado", Content = "&vEmpresaId = &pEmpresaId" }
            };

            var result = CodeHunkApplier.Apply("", hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            AssertLineCount(result, "// &vEmpresaId = &pEmpresaId /* GxBrain Agente: agente-x — sugerencia automática, agregar */", 1);
        }

        [Test]
        public void PartSoloConEspaciosYSaltosDeLinea_SeTrataComoVacia_SeInserta()
        {
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Content = "&vEmpresaId = &pEmpresaId" }
            };

            var result = CodeHunkApplier.Apply("   \n\n\t  \n", hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            AssertLineCount(result, "// &vEmpresaId = &pEmpresaId /* GxBrain Agente: agente-x — sugerencia automática, agregar */", 1);
        }

        [Test]
        public void PartVacia_Replace_Rechaza_ConMensajePropio()
        {
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.Replace, Content = "algo" }
            };

            var result = CodeHunkApplier.Apply("", hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(result, Is.Null);
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0].Reason, Does.Contain("no hay contenido que reemplazar"));
        }

        [Test]
        public void PartVacia_Delete_Rechaza_ConMensajePropio()
        {
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.Delete }
            };

            var result = CodeHunkApplier.Apply("", hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(result, Is.Null);
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0].Reason, Does.Contain("no hay contenido que eliminar"));
        }

        [Test]
        public void PartVacia_DosInsertConContenidoIdentico_SoloUnaCopia_DuplicateCountUno()
        {
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Content = "defined by EmpresaId" },
                new CodeHunk { Op = HunkOperation.InsertAfter, Content = "defined by EmpresaId" }
            };

            var result = CodeHunkApplier.Apply("", hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            Assert.That(duplicateCount, Is.EqualTo(1));
            AssertLineCount(result, "// defined by EmpresaId /* GxBrain Agente: agente-x — sugerencia automática, agregar */", 1);
        }

        // ── part vacía con mezcla de hunks (insert válido + replace inválido): todo-o-nada ───────
        // ── caso de borde del spec del Architect (03_arquitecto_specs.json, "casos_borde"), sin ──
        // ── test explícito en la entrega de Backend — agregado por QA ──────────────────────────

        [Test]
        public void PartVacia_MezclaInsertValidoConReplaceInvalido_NoAplicaNingunoDeLosDos()
        {
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Content = "defined by EmpresaId" },
                new CodeHunk { Op = HunkOperation.Replace, Content = "algo" }
            };

            var result = CodeHunkApplier.Apply("", hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(result, Is.Null);
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0].Reason, Does.Contain("no hay contenido que reemplazar"));
        }

        // ── regresión: part CON contenido sigue exigiendo ancla, sin excepción ──────────────────

        [Test]
        public void Regresion_PartConContenido_InsertConAnchorVacio_SigueRechazando()
        {
            var original = "&vTotal = 0";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "", Content = "algo" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(result, Is.Null);
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0].Reason, Does.Contain("Anchor vacío"));
        }

        [Test]
        public void Regresion_PartConContenido_AnchorExactoQueMatchea_InsertaComentadoComoHoy()
        {
            var original = "&vTotal = 0\n&vCapacidad = 1000";
            var hunks = new List<CodeHunk>
            {
                new CodeHunk { Op = HunkOperation.InsertAfter, Anchor = "&vTotal = 0", Content = "&vExtra = 1" }
            };

            var result = CodeHunkApplier.Apply(original, hunks, "agente-x", out var errors, out var duplicateCount);

            Assert.That(errors, Is.Empty);
            AssertLineCount(result, "&vTotal = 0", 1);
            AssertLineCount(result, "&vCapacidad = 1000", 1);
            AssertLineCount(result, "// &vExtra = 1 /* GxBrain Agente: agente-x — sugerencia automática, agregar */", 1);
        }

        private static void AssertLineCount(string content, string exactLine, int expectedCount)
        {
            var lines = content.Replace("\r\n", "\n").Split('\n');
            int count = 0;
            // AppendSuggestion agrega la hora de la sugerencia ("[yyyy-MM-dd HH:mm:ss]"); se ignora al comparar.
            foreach (var l in lines)
                if (System.Text.RegularExpressions.Regex.Replace(l, @" \[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\]", "") == exactLine) count++;
            Assert.That(count, Is.EqualTo(expectedCount), $"Se esperaba \"{exactLine}\" {expectedCount} vez/veces, apareció {count}.");
        }
    }
}
