using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Guided;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.ReadOnlyGuide;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.ReadOnlyGuide
{
    // Revisión con solo lectura (informe R2, hallazgos 2, 3, 5, 6, 12, 14 y 15). Las pruebas leen la KB con un delegado falso.
    [TestFixture]
    public class GuidedReviewChecksTests
    {
        private static ToolCallEntry Act(string tool, params (string Key, object Value)[] parameters)
        {
            var d = new Dictionary<string, object>();
            foreach (var p in parameters) d[p.Key] = p.Value;
            return new ToolCallEntry { Tool = tool, Parameters = d };
        }

        private static List<ToolCallEntry> Plan(params ToolCallEntry[] actions) => actions.ToList();

        // ── Punto 1: toda acción tiene comprobación ─────────────────────────────

        [Test]
        public void Punto1_DeleteObject_TieneComprobacionDeAusencia()
        {
            var checks = GuidedChecklist.Build(Plan(Act("delete_object", ("objectName", "X"), ("objectType", "Procedure"))), "es");
            Assert.That(checks.Select(c => c.Kind).ToList(), Does.Contain("object_absent"));
        }

        [Test]
        public void Punto1_DeleteObject_ObjetoExistenteEsPendiente()
        {
            var checks = GuidedChecklist.Build(Plan(Act("delete_object", ("objectName", "X"), ("objectType", "Procedure"))), "es");
            GuidedReadRunner.ReadTool read = (tool, args) => ToolResult.Ok(new { exists = true, objectName = "X", objectType = "Procedure" });
            Assert.That(GuidedReadRunner.MissingTexts(checks, read).Count, Is.EqualTo(1));
        }

        [Test]
        public void Punto1_RenameObject_ComprobaNuevoExisteYViejoNo()
        {
            var checks = GuidedChecklist.Build(Plan(Act("rename_object", ("objectName", "Viejo"), ("newObjectName", "Nuevo"), ("objectType", "Procedure"))), "es");
            Assert.That(checks.Select(c => c.Kind).ToList(), Is.EqualTo(new[] { "object_exists", "object_absent" }));

            // Estado correcto: Nuevo existe y Viejo no.
            GuidedReadRunner.ReadTool correcto = (tool, args) => ToolResult.Ok(new { exists = (args["objectName"] as string) == "Nuevo" });
            Assert.That(GuidedReadRunner.MissingTexts(checks, correcto).Count, Is.EqualTo(0));

            // Renombre sin hacer: Viejo sigue y Nuevo no existe → dos pendientes.
            GuidedReadRunner.ReadTool sinHacer = (tool, args) => ToolResult.Ok(new { exists = (args["objectName"] as string) == "Viejo" });
            Assert.That(GuidedReadRunner.MissingTexts(checks, sinHacer).Count, Is.EqualTo(2));
        }

        [Test]
        public void Punto1_AddSdtItem_ComprobaElItemEnElSdt()
        {
            var checks = GuidedChecklist.Build(Plan(Act("add_sdt_item", ("objectName", "MiSdt"), ("itemName", "Campo"), ("dataType", "VarChar"))), "es");
            Assert.That(checks.Select(c => c.Kind).ToList(), Does.Contain("sdt_item_exists"));

            GuidedReadRunner.ReadTool conItem = (tool, args) => ToolResult.Ok(new
            {
                objectName = "MiSdt",
                items = new[] { new { name = "Campo", type = "GX_VARCHAR", basedOnDomain = (string)null, isCollection = false } }
            });
            Assert.That(GuidedReadRunner.MissingTexts(checks, conItem).Count, Is.EqualTo(0));

            GuidedReadRunner.ReadTool sinItem = (tool, args) => ToolResult.Ok(new { objectName = "MiSdt", items = new object[0] });
            Assert.That(GuidedReadRunner.MissingTexts(checks, sinItem).Count, Is.EqualTo(1));
        }

        [TestCase("Etapa", 0)]
        [TestCase("Ventas.Etapa", 0)]
        [TestCase("Ventas.Tipo", 1)]
        public void AddSdtItem_DominioConOSinModulo(string requested, int missing)
        {
            var checks = GuidedChecklist.Build(Plan(Act("add_sdt_item", ("objectName", "MiSdt"), ("itemName", "Campo"), ("basedOnDomain", requested))), "es");
            GuidedReadRunner.ReadTool read = (tool, args) => ToolResult.Ok(new
            {
                objectName = "MiSdt",
                items = new[] { new { name = "Campo", type = "GX_VARCHAR", basedOnDomain = "Etapa", isCollection = false } }
            });
            Assert.That(GuidedReadRunner.MissingTexts(checks, read).Count, Is.EqualTo(missing));
        }

        [Test]
        public void Punto1_AddSdtLevel_ComprobaElNivelConSuPadre()
        {
            var checks = GuidedChecklist.Build(Plan(Act("add_sdt_level", ("objectName", "MiSdt"), ("levelName", "Lineas"), ("parentLevelName", "Pedido"))), "es");
            Assert.That(checks.Select(c => c.Kind).ToList(), Does.Contain("sdt_level_exists"));

            GuidedReadRunner.ReadTool conNivel = (tool, args) => ToolResult.Ok(new
            {
                items = new object[]
                {
                    new { name = "Pedido", items = new object[] { new { name = "Lineas", items = new object[0] } } }
                }
            });
            Assert.That(GuidedReadRunner.MissingTexts(checks, conNivel).Count, Is.EqualTo(0));

            GuidedReadRunner.ReadTool sinNivel = (tool, args) => ToolResult.Ok(new
            {
                items = new object[] { new { name = "Pedido", items = new object[0] } }
            });
            Assert.That(GuidedReadRunner.MissingTexts(checks, sinNivel).Count, Is.EqualTo(1));
        }

        [Test]
        public void Punto1_AccionSinLectura_NoSeDaPorHecha()
        {
            // Tool sin comprobación de lectura (p. ej. add_menu_option): pendiente con «confírmalo tú».
            var checks = GuidedChecklist.Build(Plan(Act("add_menu_option", ("objectName", "Menu"), ("optionName", "Salir"))), "es");
            Assert.That(checks.Count, Is.EqualTo(1));
            Assert.That(checks[0].Kind, Is.EqualTo("unverifiable"));

            GuidedReadRunner.ReadTool cualquiera = (tool, args) => ToolResult.Ok(new { exists = true });
            var missing = GuidedReadRunner.MissingTexts(checks, cualquiera);
            Assert.That(missing.Count, Is.EqualTo(1));
            Assert.That(missing[0], Does.Contain("confírmalo tú"));
        }

        [Test]
        public void Punto1_MoveObjectToFolder_ComparaElModulo()
        {
            var checks = GuidedChecklist.Build(Plan(Act("move_object_to_folder", ("objectName", "X"), ("targetFolder", "Clientes"))), "es");
            Assert.That(checks.Select(c => c.Kind).ToList(), Does.Contain("object_in_folder"));

            GuidedReadRunner.ReadTool enModulo = (tool, args) => ToolResult.Ok(new { objectName = "X", module = "Clientes" });
            Assert.That(GuidedReadRunner.MissingTexts(checks, enModulo).Count, Is.EqualTo(0));

            GuidedReadRunner.ReadTool otroModulo = (tool, args) => ToolResult.Ok(new { objectName = "X", module = "Ventas" });
            Assert.That(GuidedReadRunner.MissingTexts(checks, otroModulo).Count, Is.EqualTo(1));
        }

        [Test]
        public void Punto1_SetWebformContent_ComprobaCadaControl()
        {
            var written = "<GxMultiForm><control controlName=\"TxtCliente\" variable=\"&Cliente\"/></GxMultiForm>";
            var checks = GuidedChecklist.Build(Plan(Act("set_webform_content", ("objectName", "PanelCliente"), ("objectType", "WebPanel"), ("content", written))), "es");
            Assert.That(checks.Select(c => c.Kind).ToList(), Does.Contain("form_controls"));

            GuidedReadRunner.ReadTool sinControl = (tool, args) => ToolResult.Ok(new { content = "<GxMultiForm/>" });
            Assert.That(GuidedReadRunner.MissingTexts(checks, sinControl).Count, Is.EqualTo(1));

            GuidedReadRunner.ReadTool conControl = (tool, args) => ToolResult.Ok(new { content = written });
            Assert.That(GuidedReadRunner.MissingTexts(checks, conControl).Count, Is.EqualTo(0));
        }

        [Test]
        public void Punto1_ListaVaciaNoEsCompleto()
        {
            // Un plan con acciones nunca queda sin comprobaciones: el flujo lo reporta como pendiente.
            var flow = new GuidedReviewFlow();
            GuidedReadRunner.ReadTool read = (tool, args) => ToolResult.Ok(new { exists = true });
            flow.Apply("p-vacio", Plan(Act("add_menu_option", ("objectName", "Menu"))), "es", a => null, read);
            var result = flow.Apply("p-vacio", Plan(Act("add_menu_option", ("objectName", "Menu"))), "es", a => null, read);
            Assert.That(result.Kind, Is.EqualTo(GuidedApplyKind.Pending));
        }

        // ── Punto 2: contenido, no solo el nombre ───────────────────────────────

        [Test]
        public void Punto2_EventoVacioEsFaltaElCodigo()
        {
            var checks = GuidedChecklist.Build(Plan(Act("add_event", ("objectName", "T"), ("objectType", "Transaction"), ("eventName", "Guardar"), ("eventCode", "Commit"))), "es");

            GuidedReadRunner.ReadTool cabeceraSola = (tool, args) => ToolResult.Ok(new { events = "Event 'Guardar'\n\tEndEvent\n" });
            Assert.That(GuidedReadRunner.MissingTexts(checks, cabeceraSola).Count, Is.EqualTo(1));

            GuidedReadRunner.ReadTool conCodigo = (tool, args) => ToolResult.Ok(new { events = "Event 'Guardar'\n\tCommit\nEndEvent\n" });
            Assert.That(GuidedReadRunner.MissingTexts(checks, conCodigo).Count, Is.EqualTo(0));
        }

        [Test]
        public void Punto2_VariableConOtroTipoEsPendiente()
        {
            var checks = GuidedChecklist.Build(Plan(Act("add_variable", ("objectName", "P"), ("objectType", "Procedure"), ("variableName", "v"), ("dataType", "VarChar"), ("length", 20))), "es");

            GuidedReadRunner.ReadTool tipoDistinto = (tool, args) => ToolResult.Ok(new { variables = new[] { new { name = "v", dataType = "GX_NUMERIC", length = 8 } } });
            Assert.That(GuidedReadRunner.MissingTexts(checks, tipoDistinto).Count, Is.EqualTo(1));

            GuidedReadRunner.ReadTool tipoIgual = (tool, args) => ToolResult.Ok(new { variables = new[] { new { name = "v", dataType = "GX_VARCHAR", length = 20 } } });
            Assert.That(GuidedReadRunner.MissingTexts(checks, tipoIgual).Count, Is.EqualTo(0));
        }

        [Test]
        public void Punto2_NivelTieneSuClave()
        {
            var checks = GuidedChecklist.Build(Plan(Act("add_transaction_level", ("objectName", "T"), ("levelName", "Lineas"), ("keyAttributeName", "LineaId"))), "es");
            Assert.That(checks.Select(c => c.Kind).ToList(), Is.EqualTo(new[] { "level_in_transaction", "attribute_in_transaction" }));

            // El nivel existe pero su clave no está en él (levelIndex 1 = primer nivel creado).
            GuidedReadRunner.ReadTool sinClave = (tool, args) =>
                tool == "get_transaction_levels"
                    ? ToolResult.Ok(new { levels = new[] { new { levelName = "Lineas" } } })
                    : ToolResult.Ok(new { attributes = new object[0] });
            Assert.That(GuidedReadRunner.MissingTexts(checks, sinClave).Count, Is.EqualTo(1));
        }

        // ── Punto 3: se decide por objeto ───────────────────────────────────────

        [Test]
        public void Punto3_BorrarYCrearElMismoObjetoNoQuitaNinguna()
        {
            var flow = new GuidedReviewFlow();
            GuidedReadRunner.ReadTool read = (tool, args) => ToolResult.Ok(new { exists = true });
            var actions = Plan(
                Act("delete_object", ("objectName", "X"), ("objectType", "Procedure")),
                Act("create_object", ("objectName", "X"), ("objectType", "Procedure")));
            flow.Apply("p-3", actions, "es", a => null, read);

            var kept = flow.DropSatisfied("p-3", actions, "es", read, out int dropped);
            Assert.That(kept.Count, Is.EqualTo(2));
            Assert.That(dropped, Is.EqualTo(0));
        }

        // ── Punto 5: el plan se registra solo si la guía salió bien; completo no vuelve a dar la guía ──

        [Test]
        public void Punto5_GuiaFallidaNoRegistraElPlan()
        {
            var flow = new GuidedReviewFlow();
            GuidedReadRunner.ReadTool read = (tool, args) => ToolResult.Ok(new { exists = true });
            // set_part_content lee el texto actual para la guía: si falla, la guía no se arma.
            var actions = Plan(Act("set_part_content", ("objectName", "P"), ("objectType", "Procedure"), ("partName", "SourcePart"), ("content", "x = 1")));

            var result = flow.Apply("p-5", actions, "es", a => throw new InvalidOperationException("lectura fallida"), read);

            Assert.That(result.Kind, Is.EqualTo(GuidedApplyKind.Pending));
            Assert.That(flow.IsGuided("p-5"), Is.False);
        }

        [Test]
        public void Punto5_PlanCompletoNoVuelveADarLaGuia()
        {
            var flow = new GuidedReviewFlow();
            GuidedReadRunner.ReadTool existe = (tool, args) => ToolResult.Ok(new { exists = true });
            var actions = Plan(Act("create_object", ("objectName", "X"), ("objectType", "Procedure")));

            flow.Apply("p-15", actions, "es", a => null, existe);
            var completo = flow.Apply("p-15", actions, "es", a => null, existe);
            Assert.That(completo.Kind, Is.EqualTo(GuidedApplyKind.Complete));

            var despues = flow.Apply("p-15", actions, "es", a => null, existe);
            Assert.That(despues.Kind, Is.EqualTo(GuidedApplyKind.AlreadyComplete));
        }
    }
}
