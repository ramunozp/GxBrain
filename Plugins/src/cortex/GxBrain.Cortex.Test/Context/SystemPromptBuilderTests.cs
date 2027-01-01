using System.Collections.Generic;
using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class SystemPromptBuilderTests
    {
        [Test]
        public void Tono_EnTerminal_EsObligatorioYPreservaBloques()
        {
            var term = SystemPromptBuilder.Build(new SystemPromptOptions { JsonActions = false, Tone = "Habla como un ogro." });
            var chat = SystemPromptBuilder.Build(new SystemPromptOptions { JsonActions = true, Tone = "Habla como un ogro." });
            StringAssert.Contains("TONO OBLIGATORIO", term);
            StringAssert.Contains("GXBRAIN EN ACCIÓN", term);
            StringAssert.Contains("bloques \"pensando\"", term);
            StringAssert.Contains("explicaciones de tus propios bloques", term);
            StringAssert.DoesNotContain("TONO OBLIGATORIO", chat);
            StringAssert.Contains("solo estilo en explanation", chat);
            StringAssert.DoesNotContain("TONO", SystemPromptBuilder.Build(new SystemPromptOptions { JsonActions = false, Tone = "" }));
        }

        // Cliente externo: manda el idioma de la conversación, no el configurado en el panel.
        [TestCase("es")]
        [TestCase("en")]
        [TestCase("pt")]
        public void Idioma_ClienteExterno_SigueAlUsuario(string language)
        {
            var term = SystemPromptBuilder.Build(new SystemPromptOptions { JsonActions = false, Language = language, FollowUserLanguage = true });
            StringAssert.Contains("usa el idioma en que te habla el usuario", term);
            StringAssert.Contains("NUNCA traduzcas los NOMBRES", term);
            StringAssert.DoesNotContain("IDIOMA DE RESPUESTA", term);
            StringAssert.DoesNotContain("RESPONSE LANGUAGE", term);
            StringAssert.DoesNotContain("IDIOMA DE RESPOSTA", term);

            var chat = SystemPromptBuilder.Build(new SystemPromptOptions { Language = "es" });
            StringAssert.Contains("COMPLETAMENTE EN ESPAÑOL", chat);
        }

        [Test]
        public void Build_IncludesTone_JsonRule_AndToolCounts()
        {
            var opts = new SystemPromptOptions
            {
                Tone = "formal y conciso",
                ReadToolCount = 35,
                WriteToolCount = 33
            };

            var prompt = SystemPromptBuilder.Build(opts);

            Assert.That(prompt, Does.Contain("formal y conciso"));
            Assert.That(prompt, Does.Contain("JSON"));
            Assert.That(prompt, Does.Contain("35"));
            Assert.That(prompt, Does.Contain("33"));
            Assert.That(prompt, Does.Contain("Herramientas de LECTURA"));
            Assert.That(prompt, Does.Contain("Herramientas de ESCRITURA"));
        }

        // Chat y Terminal distinguen modo con reglas duras inline (HTML vs markdown).
        // Sin contradicción de formato entre modos.
        [Test]
        public void Build_ChatYTerminal_DistinguenModoYReferencianMdCorrectos()
        {
            var chat = SystemPromptBuilder.Build(new SystemPromptOptions { JsonActions = true });
            var term = SystemPromptBuilder.Build(new SystemPromptOptions { JsonActions = false });

            Assert.That(chat, Does.Contain("JSON"),  "el chat exige respuesta JSON");
            Assert.That(chat, Does.Contain("'table'"), "el chat exige tablas via el campo 'table', no HTML");
            Assert.That(chat, Does.Contain("HTML"),    "el chat permite HTML en explanation");

            Assert.That(term, Does.Contain("TEXTO"),    "el terminal exige texto natural");
            Assert.That(term, Does.Contain("markdown"), "el terminal recomienda markdown");
            Assert.That(term, Does.Contain("NO uses HTML"), "el terminal prohíbe HTML");

            Assert.That(chat, Does.Contain("GXBRAIN_CHAT.md"),    "el chat referencia sus reglas extendidas");
            Assert.That(term, Does.Contain("GXBRAIN_TERMINAL.md"), "el terminal referencia sus reglas extendidas");
            Assert.That(chat, Does.Contain("GXBRAIN_COMMON.md"),  "el chat referencia las reglas comunes");
            Assert.That(term, Does.Contain("GXBRAIN_COMMON.md"),  "el terminal referencia las reglas comunes");

            Assert.That(chat, Does.Not.Contain("SOLO tools de ESCRITURA"), "no debe quedar la contradicción vieja");
        }

        [Test]
        public void Build_MessageCount_Cada10_AgregaRecordatorio()
        {
            var sinRecordatorio = SystemPromptBuilder.Build(new SystemPromptOptions
                { JsonActions = true, MessageCount = 5 });
            var conRecordatorio = SystemPromptBuilder.Build(new SystemPromptOptions
                { JsonActions = true, MessageCount = 10 });

            Assert.That(sinRecordatorio, Does.Not.Contain("RECORDATORIO"), "msg 5 no debe tener recordatorio");
            Assert.That(conRecordatorio, Does.Contain("RECORDATORIO"), "msg 10 debe tener recordatorio");
            Assert.That(conRecordatorio, Does.Contain("GXBRAIN_COMMON.md"), "recordatorio debe referenciar COMMON");
            Assert.That(conRecordatorio, Does.Contain("GXBRAIN_CHAT.md"), "recordatorio debe referenciar CHAT en modo chat");
        }

        [Test]
        public void Build_MessageCount_Cada20_TambienRecordatorio()
        {
            var r = SystemPromptBuilder.Build(new SystemPromptOptions
                { JsonActions = false, MessageCount = 20 });
            Assert.That(r, Does.Contain("RECORDATORIO"), "msg 20 debe tener recordatorio");
            Assert.That(r, Does.Contain("GXBRAIN_TERMINAL.md"), "recordatorio debe referenciar TERMINAL en modo terminal");
        }

        [Test]
        public void Build_MessageCount_0_SinRecordatorio()
        {
            var r = SystemPromptBuilder.Build(new SystemPromptOptions { MessageCount = 0 });
            Assert.That(r, Does.Not.Contain("RECORDATORIO"), "msg 0 no debe tener recordatorio");
        }

        [Test]
        public void Build_Agente_NuncaPideAprobacion()
        {
            var agent = SystemPromptBuilder.Build(new SystemPromptOptions
                { JsonActions = true, IsAgent = true });

            Assert.That(agent, Does.Contain("NUNCA pidas"), "agente debe prohibir pedir aprobación");
            Assert.That(agent, Does.Contain("AGENTE AUTOMÁTICO"), "debe identificarse como agente");
            Assert.That(agent, Does.Contain("Sin pedir aprobación"), "debe instruir devolver las acciones sin pedir aprobación");
            Assert.That(agent, Does.Contain("validate_plan"), "debe instruir validar el plan");

            Assert.That(agent, Does.Not.Contain("pide su aprobación"), "agente no debe pedir aprobación explícita");
            Assert.That(agent, Does.Not.Contain("espera la aprobación"), "agente no debe esperar aprobación");
            Assert.That(agent, Does.Not.Contain("botones Aprobar"), "agente no menciona botones");
            Assert.That(agent, Does.Not.Contain("GXBRAIN_CHAT.md"), "agente no referencia CHAT");
        }

        [Test]
        public void Build_Chat_SiPideAprobacion()
        {
            var chat = SystemPromptBuilder.Build(new SystemPromptOptions
                { JsonActions = true, IsAgent = false });

            Assert.That(chat, Does.Contain("pide su aprobación"), "chat debe pedir aprobación");
            Assert.That(chat, Does.Contain("GXBRAIN_CHAT.md"), "chat referencia CHAT");
            Assert.That(chat, Does.Not.Contain("NUNCA pidas"), "chat no debe contener directiva de agente");
        }
    }
}
