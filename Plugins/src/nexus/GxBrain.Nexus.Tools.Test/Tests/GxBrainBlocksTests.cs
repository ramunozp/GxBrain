using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Formatting;
using GxBrain.Core.Models;
using GxBrain.Core.Validation;
using GxBrain.Nexus.Plugin.Mcp;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class GxBrainBlocksTests
    {
        [Test]
        public void Accion_LlevaBandaYRielMacizoEnCadaPaso()
        {
            var text = GxBrainBlocks.Action("escribí en la KB", new[] { GxBrainBlocks.Working("guardando"), GxBrainBlocks.Done("2 objetos") });
            var lines = text.Split('\n');

            Assert.That(lines[0], Does.StartWith(GxBrainBlocks.ActionQuote + GxBrainBlocks.ActionBanner + " ▸ escribí en la KB"));
            Assert.That(lines.Skip(1).All(l => l.StartsWith(GxBrainBlocks.ActionQuote + GxBrainBlocks.ActionRail + "  ")), Is.True, text);
        }

        [Test]
        public void Respuesta_PoneRielEnElTexto_YDejaElCodigoTalCual()
        {
            var text = GxBrainBlocks.Answer("PLAN", "Crear objeto\n```genexus\nEvent 'X'\nEndEvent\n```\nFin");
            var lines = text.Replace("\r\n", "\n").Split('\n');

            Assert.That(lines[0], Is.EqualTo("┏━ PLAN"));
            Assert.That(lines, Does.Contain(GxBrainBlocks.AnswerRail + "  Crear objeto"));
            Assert.That(lines, Does.Contain("Event 'X'"), "el código no debe llevar riel");
            Assert.That(lines.Last(), Is.EqualTo("┗━━"));
        }

        [Test]
        public void Pregunta_UsaRielDoble()
        {
            var lines = GxBrainBlocks.Question("¿Apruebas?").Replace("\r\n", "\n").Split('\n');
            Assert.That(lines[0], Is.EqualTo("╔═ PREGUNTA PARA TI"));
            Assert.That(lines[1], Is.EqualTo(GxBrainBlocks.QuestionRail + "  ¿Apruebas?"));
        }

        // Claude Code corta las instrucciones de un servidor MCP a los 4.096 caracteres: todo debe caber, y el
        // formato va primero para que nunca se pierda.
        [Test]
        public void Instrucciones_CabenEnElLimiteDeClaudeCode_YEmpiezanPorElFormato()
        {
            var instructions = McpServerInstructions.Get();
            Assert.That(instructions.Length, Is.LessThanOrEqualTo(4096), $"largo actual {instructions.Length}");
            Assert.That(instructions, Does.StartWith(GxBrainBlocks.FormatGuide()));
        }

        // El bloque de GxBrain en CLAUDE.md/AGENTS.md se pone o se actualiza sin tocar lo que escribió el usuario.
        [Test]
        public void BloqueMantenido_ConservaElTextoDelUsuario_YSeActualiza()
        {
            var primero = ManagedBlock.Upsert("# Mis notas\nNo tocar.", "v1");
            var segundo = ManagedBlock.Upsert(primero + "\nOtra nota del usuario.", "v2");

            Assert.That(segundo, Does.StartWith("# Mis notas\nNo tocar."));
            Assert.That(segundo, Does.Contain("Otra nota del usuario."));
            Assert.That(segundo, Does.Contain("v2"));
            Assert.That(segundo, Does.Not.Contain("v1"));
            Assert.That(segundo.Split(new[] { ManagedBlock.Start }, StringSplitOptions.None).Length, Is.EqualTo(2), "un solo bloque");
            Assert.That(ManagedBlock.Upsert(segundo, "v2"), Is.EqualTo(segundo), "sin cambios no reescribe");
        }
    }
}
