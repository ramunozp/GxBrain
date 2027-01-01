using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Validation;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    // Cobertura nueva (corrida 2026-07-23_222309_autoaccept-validacion-tarjeta-agente, build
    // 1651/1652): AgentCodeDomainValidator no tenía ninguna suite de tests (confirmado por Backend
    // en 04_backend_report.md, "no existe una suite de tests dedicada... ni para R1/R2/R3
    // tampoco"). Cubre R1 (eventos duplicados), R2 (New/EndNew), R3 (For Each de acceso a BD) y R4
    // (nombre de evento válido para Transaction).
    [TestFixture]
    public class AgentCodeDomainValidatorTests
    {
        private const string ObjType = "Transaction";
        private const string PartName = "EventsPart";

        // ── R1: eventos duplicados ────────────────────────────────────────────

        [Test]
        public void R1_DosEventosMismoNombre_EsInvalido()
        {
            var content = "Event Start\n    &v = 1\nEndEvent\nEvent Start\n    &v = 2\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName);
            Assert.That(violations.Any(v => v.Contains("duplicado")), Is.True,
                "Dos bloques Event con el mismo nombre deben marcarse como duplicado.");
        }

        [Test]
        public void R1_DosEventosNombresDistintos_EsValido()
        {
            var content = "Event Start\n    &v = 1\nEndEvent\nEvent Exit\n    &v = 2\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName);
            Assert.That(violations, Is.Empty,
                "Dos eventos de sistema válidos con nombres distintos no deben generar ninguna violación.");
        }

        // ── R2: New/EndNew en evento de Transaction ───────────────────────────

        [Test]
        public void R2_NewEndNewEnEventoDeTransaction_EsInvalido()
        {
            var content = "Event Start\n    New\n        Cliente.Id = 1\n    EndNew\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName);
            Assert.That(violations.Any(v => v.Contains("New") && v.Contains("EndNew")), Is.True,
                "El comando New/EndNew dentro de un evento de Transaction debe marcarse como inválido.");
        }

        [Test]
        public void R2_NewDentroDeStringLiteral_NoSeMarca_FalsoPositivoEvitado()
        {
            var content = "Event Start\n    Msg('Please choose New option')\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName);
            Assert.That(violations, Is.Empty,
                "'New' dentro de un literal de string (Msg('...New...')) no debe marcarse como comando real.");
        }

        // ── R3: For Each de acceso a BD (Where/Order) vs. For Each anidado de niveles ─

        [Test]
        public void R3_ForEachConWhereOOrder_EsInvalido()
        {
            var content = "Event Start\n    For Each Cliente Where Estado = 1\n    EndFor\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName);
            Assert.That(violations.Any(v => v.Contains("For Each")), Is.True,
                "For Each con cláusula Where/Order en la misma línea (acceso a tabla base) debe marcarse.");
        }

        [Test]
        public void R3_ForEachAnidadoDeNiveles_SinWhereNiOrder_EsValido()
        {
            var content = "Event Start\n    For Each TarjetaCliente\n        For Each TarjetaCliente.NivelName\n        EndFor\n    EndFor\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName);
            Assert.That(violations, Is.Empty,
                "For Each anidado de niveles (válido en Transaction), sin Where/Order, no debe marcarse " +
                "— el validador es deliberadamente conservador (ver comentario R3 en el código real).");
        }

        // ── R4: nombre de Event contra la lista cerrada de eventos de Transaction ─────

        [Test]
        public void R4a_EventAfterInsert_EsInvalido_YRedirigeAlMecanismoReal()
        {
            var content = "Event AfterInsert\n    &v = 1\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName);
            Assert.That(violations.Any(v => v.Contains("AfterInsert") && v.Contains("on AfterInsert;")), Is.True,
                "'Event AfterInsert' debe marcarse como inválido, con mensaje que redirige a 'Rule ... on AfterInsert;'.");
        }

        [Test]
        public void R4_EventoCustomEntreComillas_NuncaSeMarca()
        {
            var content = "Event 'MiEventoCustom'\n    &v = 1\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName);
            Assert.That(violations, Is.Empty,
                "Un evento propio con nombre entre comillas debe permitirse siempre, nunca marcarse.");
        }

        [Test]
        public void R4_EventStart_EsValido()
        {
            var content = "Event Start\n    &v = 1\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName);
            Assert.That(violations, Is.Empty, "'Event Start' es un nombre real de la whitelist — no debe marcarse.");
        }

        [Test]
        public void R4_EventAfterTrn_DosPalabras_EsValido()
        {
            var content = "Event After Trn\n    &v = 1\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName);
            Assert.That(violations, Is.Empty,
                "'Event After Trn' (dos palabras) debe normalizarse a 'AfterTrn' y reconocerse como válido.");
        }

        [Test]
        public void R4b_NombreDeSistemaFueraDeLaLista_SoloAvisa()
        {
            var content = "Event Foo\n    &v = 1\nEndEvent";
            var warnings = new List<string>();
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName, warnings);
            Assert.That(violations, Is.Empty, "La lista de eventos es propia: no puede rechazar.");
            Assert.That(warnings.Any(v => v.Contains("no es un evento valido de Transaction")), Is.True);
        }

        [TestCase("Event Start\n    &Messages = new()\nEndEvent")]
        [TestCase("Event Start\n    &Item =\n    new()\nEndEvent")]
        [TestCase("Event Start\n    /* crear con\n    New\n    */\n    msg(\"New\")\nEndEvent")]
        public void R2_OperadorNewYComentarios_NoSeMarcan(string content)
        {
            Assert.That(AgentCodeDomainValidator.Validate(content, ObjType, PartName), Is.Empty);
        }

        [Test]
        public void R4_EventoDeControlConPunto_NuncaSeMarca()
        {
            var content = "Event Grid1.Load\n    &v = 1\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, ObjType, PartName);
            Assert.That(violations, Is.Empty,
                "Un evento de control (nombre con punto, ej. Grid1.Load) debe permitirse siempre.");
        }

        // ── Alcance: R2/R3/R4 solo aplican a Transaction EventsPart ───────────

        [Test]
        public void R2R3R4_FueraDeTransactionEventsPart_NoSeAplican()
        {
            // Mismo contenido que dispararía R2/R4 en Transaction, pero con otro tipo/part: no debe
            // marcarse nada (R2/R3/R4 están acotados a Transaction/EventsPart, ver Validate()).
            var content = "Event AfterInsert\n    New\n    EndNew\nEndEvent";
            var violations = AgentCodeDomainValidator.Validate(content, "WebPanel", "EventsPart");
            Assert.That(violations, Is.Empty,
                "R2/R3/R4 no deben aplicarse fuera de Transaction EventsPart (alcance acotado a propósito).");
        }
    }
}
