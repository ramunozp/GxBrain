using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    // Necesita GeneXus instalado para instanciar KbToolBase (Artech imports via JIT).
    [TestFixture]
    public class KbToolBaseParameterValidationTests
    {
        private static readonly bool _gxAvailable = GxTestEnvironment.IsAvailable;

        private void SkipIfNoGx()
        {
            if (!_gxAvailable)
                Assert.Inconclusive("GeneXus no disponible — test omitido.");
        }

        // Tool de prueba — ExecuteCore nunca accede al SDK Artech
        private class StubTool : KbToolBase
        {
            public override string Name        => "stub_tool";
            public override string Description => "Stub para tests de validación de parámetros.";
            public override IReadOnlyList<ToolParameter> Parameters => Params(
                Required("requiredParam", "string", "Parámetro obligatorio"),
                Optional("optionalParam", "string", "Parámetro opcional", null)
            );

            public bool ExecuteCoreCalled { get; private set; }

            protected override ToolResult ExecuteCore(SessionContext session,
                IReadOnlyDictionary<string, object> parameters)
            {
                ExecuteCoreCalled = true;
                return ToolResult.Ok(new { reached = true });
            }
        }

        // Tool con múltiples params requeridos
        private class MultiParamTool : KbToolBase
        {
            public override string Name        => "multi_param_tool";
            public override string Description => "Multi-param stub.";
            public override IReadOnlyList<ToolParameter> Parameters => Params(
                Required("objectName", "string", "Nombre del objeto"),
                Required("objectType", "string", "Tipo del objeto"),
                Optional("description", "string", "Descripción", null)
            );

            protected override ToolResult ExecuteCore(SessionContext session,
                IReadOnlyDictionary<string, object> parameters)
                => ToolResult.Ok(new { ok = true });
        }

        [Test]
        public void Execute_NullSession_ReturnsFail()
        {
            SkipIfNoGx();
            var tool   = new StubTool();
            var result = tool.Execute(null, new Dictionary<string, object>());
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("SessionContext"));
        }

        [Test]
        public void Execute_MissingRequiredParam_ReturnsFail()
        {
            SkipIfNoGx();
            var tool   = new StubTool();
            var result = tool.Execute(new SessionContext("kb", "conn"),
                                      new Dictionary<string, object>());
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("requiredParam"));
        }

        [Test]
        public void Execute_EmptyRequiredParam_ReturnsFail()
        {
            SkipIfNoGx();
            var tool   = new StubTool();
            var result = tool.Execute(new SessionContext("kb", "conn"),
                new Dictionary<string, object> { { "requiredParam", "" } });
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("requiredParam"));
        }

        [Test]
        public void Execute_WhitespaceRequiredParam_ReturnsFail()
        {
            SkipIfNoGx();
            var tool   = new StubTool();
            var result = tool.Execute(new SessionContext("kb", "conn"),
                new Dictionary<string, object> { { "requiredParam", "   " } });
            Assert.That(result.Success, Is.False);
        }

        [Test]
        public void Execute_WithRequiredParam_ReachesExecuteCore()
        {
            SkipIfNoGx();
            var tool = new StubTool();
            tool.Execute(new SessionContext("kb", "conn"),
                new Dictionary<string, object> { { "requiredParam", "valid_value" } });
            Assert.That(tool.ExecuteCoreCalled, Is.True,
                "ExecuteCore debe alcanzarse cuando los params requeridos están presentes.");
        }

        [Test]
        public void Execute_OptionalParamAbsent_StillReachesExecuteCore()
        {
            SkipIfNoGx();
            var tool = new StubTool();
            tool.Execute(new SessionContext("kb", "conn"),
                new Dictionary<string, object> { { "requiredParam", "val" } });
            Assert.That(tool.ExecuteCoreCalled, Is.True,
                "La ausencia de parámetros opcionales no debe bloquear la ejecución.");
        }

        [Test]
        public void Execute_MultiParam_FailsOnFirstMissing()
        {
            SkipIfNoGx();
            var tool   = new MultiParamTool();
            var result = tool.Execute(new SessionContext("kb", "conn"),
                new Dictionary<string, object>
                {
                    // objectName ausente, objectType presente
                    { "objectType", "Procedure" }
                });
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("objectName"));
        }

        [Test]
        public void Execute_MultiParam_FailsOnSecondMissing()
        {
            SkipIfNoGx();
            var tool   = new MultiParamTool();
            var result = tool.Execute(new SessionContext("kb", "conn"),
                new Dictionary<string, object>
                {
                    { "objectName", "MiProcedure" }
                    // objectType ausente
                });
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("objectType"));
        }

        [Test]
        public void Execute_ErrorReturnsToolResultFail_NotException()
        {
            SkipIfNoGx();
            var tool = new StubTool();
            // Aunque ExecuteCore sería alcanzado, el SDK Artech fallará (no hay KB).
            // El contrato garantiza que Execute NUNCA lanza excepción — siempre retorna ToolResult.
            Assert.DoesNotThrow(() =>
                tool.Execute(new SessionContext("kb", "conn"),
                    new Dictionary<string, object> { { "requiredParam", "val" } }));
        }
    }
}
