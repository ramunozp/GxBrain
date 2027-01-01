#if GX16
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Tools.Gx16;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Design;
using GxBrain.Nexus.Tools.Tools.Design.Import;
using GxBrain.Nexus.Tools.Tools.UiTools;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Gx16
{
    /// <summary>
    /// Build GeneXus 16 (Run-Tests.ps1 -Gx 16): las tools de funciones que no existen en GX16 responden con el
    /// mensaje de GX16 sin tocar la KB, y Claude recibe el aviso de versión al conectarse.
    /// </summary>
    [TestFixture]
    public class Gx16ToolsTests
    {
        private static readonly SessionContext Session = new SessionContext("test-gx16", "Data Source=test");

        private static IEnumerable<TestCaseData> ToolsDeshabilitadas()
        {
            yield return new TestCaseData(new CreateDesignTool(),
                P("name", "DSO_X", "tokensJson", "{}"), Gx16Support.DesignSystemUnavailable).SetName("create_design");
            yield return new TestCaseData(new DumpDsoTool(), P("name", "DSO_X"), Gx16Support.DesignSystemUnavailable).SetName("dump_dso");
            yield return new TestCaseData(new ListDsosTool(), P(), Gx16Support.DesignSystemUnavailable).SetName("list_dsos");
            yield return new TestCaseData(new ApplyDesignTool(), P(), Gx16Support.DesignSystemUnavailable).SetName("apply_design");
            yield return new TestCaseData(new ImportTemplateTool(), P("url", "https://example.com/"),
                Gx16Support.DesignSystemUnavailable).SetName("import_template");
            yield return new TestCaseData(new CreateMasterPageTool(), P(), Gx16Support.MasterPageUnavailable).SetName("create_masterpage");
            yield return new TestCaseData(new AddUrlRewriteRuleTool(),
                P("objectName", "Rw", "friendlyName", "x", "targetObject", "Wp"), Gx16Support.UrlRewriteUnavailable)
                .SetName("add_urlrewrite_rule");
        }

        [TestCaseSource(nameof(ToolsDeshabilitadas))]
        public void ToolDeshabilitada_RespondeMensajeDeGx16(KbToolBase tool, Dictionary<string, object> parameters, string expected)
        {
            ToolResult result = tool.Execute(Session, parameters);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo(expected));
        }

        [Test]
        public void InstruccionesMcp_IncluyenAvisoDeGx16()
        {
            string instructions = McpServerInstructions.Get();

            Assert.That(instructions, Does.Contain(GxBrain.Cortex.Context.GxVersionKnowledge.Gx16Notice));
        }

        private static Dictionary<string, object> P(params string[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }
    }
}
#endif
