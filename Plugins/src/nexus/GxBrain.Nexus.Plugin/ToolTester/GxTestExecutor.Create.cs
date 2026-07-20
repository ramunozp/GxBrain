using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Infrastructure;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.ToolTester.TestData;

namespace GxBrain.Nexus.Plugin.ToolTester
{
    // Fase CREATE — ver GxTestExecutor.cs para la orquestación (RunCreate).
    public partial class GxTestExecutor
    {
        // ── FASE 1: CREATE ────────────────────────────────────────────────────

        private void PhaseCreate()
        {
            Log.Info("=== FASE 1: CREATE ===");
            OnPhaseProgress?.Invoke(GxTestPhase.Create, 0, GxTestObjects.All.Count);

            var toolsToRun = GxTestObjects.All
                .Select(obj => new ToolOperation
                {
                    ToolName   = "create_object",
                    ObjectName = obj.Name,
                    ObjectType = obj.Type,
                    Phase      = GxTestPhase.Create,
                    Args       = new Dictionary<string, object>
                    {
                        { "objectName", obj.Name },
                        { "objectType", obj.Type },
                        { "description", obj.Description }
                    }
                }).ToList();

            _totalSteps = toolsToRun.Count;
            _currentStep = 0;

            foreach (var op in toolsToRun)
            {
                if (_cts.Token.IsCancellationRequested) break;
                _currentStep++;
                OnPhaseProgress?.Invoke(GxTestPhase.Create, _currentStep, _totalSteps);

                var start = DateTime.Now;
                var prueba = FormatPrueba(op.Args);
                var tool   = _registry.Get(op.ToolName);
                if (tool == null)
                {
                    RecordResult(GxTestResult.Fail(op.ToolName, op.Phase,
                        $"Tool '{op.ToolName}' no encontrada en registry", op.ObjectName, op.ObjectType, prueba));
                    continue;
                }

                try
                {
                    var toolResult = tool.Execute(_session, op.Args);
                    var success    = toolResult.Success && toolResult.Data != null;
                    var result     = success
                        ? GxTestResult.Ok(op.ToolName, op.Phase, op.ObjectName, op.ObjectType, toolResult.Data, prueba)
                        : GxTestResult.Fail(op.ToolName, op.Phase,
                            toolResult.Error ?? "create_object retornó null data", op.ObjectName, op.ObjectType, prueba);
                    result.StartTime = start;
                    result.EndTime   = DateTime.Now;
                    RecordResult(result);
                    if (success)
                        _report.CreatedObjects.Add($"{op.ObjectName} ({op.ObjectType})");
                }
                catch (Exception ex)
                {
                    Log.Error($"Excepcion en create_object({op.ObjectName}/{op.ObjectType})", ex);
                    RecordResult(Failed(op.ToolName, op.Phase, ex.Message, op.ObjectName, op.ObjectType, start, prueba));
                }
            }
        }

    }
}
