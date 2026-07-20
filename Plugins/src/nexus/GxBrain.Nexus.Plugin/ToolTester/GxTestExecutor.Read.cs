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
    // Fase READ — ver GxTestExecutor.cs para la orquestación (RunRead).
    public partial class GxTestExecutor
    {
        // ── FASE 2: READ ──────────────────────────────────────────────────────

        private void PhaseRead()
        {
            Log.Info("=== FASE 2: READ ===");
            var ops = GetReadOperations();
            _totalSteps = ops.Count;
            _currentStep = 0;
            foreach (var op in ops)
            {
                if (_cts.Token.IsCancellationRequested) break;
                _currentStep++;
                OnPhaseProgress?.Invoke(GxTestPhase.Read, _currentStep, _totalSteps);
                ExecuteToolOperation(op);
            }
        }

        private List<ToolOperation> GetReadOperations()
        {
            var ops = new List<ToolOperation>();

            // ── IDE tools (no requieren objeto) ──────────────────────────────
            ops.Add(ReadOp("get_kb_info",           null, null, new Dictionary<string, object>()));
            ops.Add(ReadOp("get_active_environment", null, null, new Dictionary<string, object>()));
            ops.Add(ReadOp("list_open_objects",      null, null, new Dictionary<string, object>()));

            // ── list_objects_by_type por tipos representativos ────────────────
            foreach (var tipo in new[] { "Procedure", "Transaction", "SDT", "Domain" })
            {
                ops.Add(ReadOp("list_objects_by_type", null, tipo, new Dictionary<string, object>
                {
                    { "objectType", tipo },
                    { "maxResults", 10 }
                }));
            }

            // ── search_kb_objects ─────────────────────────────────────────────
            ops.Add(ReadOp("search_kb_objects", null, null, new Dictionary<string, object>
            {
                { "nameFilter", GxTestObjects.Prefix }
            }));

            // ── Por cada objeto de prueba ─────────────────────────────────────
            foreach (var obj in GxTestObjects.All)
            {
                // check_object_exists
                ops.Add(ReadOp("check_object_exists", obj.Name, obj.Type, new Dictionary<string, object>
                {
                    { "objectName", obj.Name },
                    { "objectType", obj.Type }
                }));

                // get_object_type — solo nombre, sin tipo
                ops.Add(ReadOp("get_object_type", obj.Name, obj.Type, new Dictionary<string, object>
                {
                    { "objectName", obj.Name }
                }));

                // get_available_parts
                ops.Add(ReadOp("get_available_parts", null, obj.Type, new Dictionary<string, object>
                {
                    { "objectType", obj.Type }
                }));

                // get_object_context (con tipo)
                ops.Add(ReadOp("get_object_context", obj.Name, obj.Type, new Dictionary<string, object>
                {
                    { "objectName", obj.Name },
                    { "objectType", obj.Type }
                }));

                // get_object_properties
                ops.Add(ReadOp("get_object_properties", obj.Name, obj.Type, new Dictionary<string, object>
                {
                    { "objectName", obj.Name },
                    { "objectType", obj.Type }
                }));

                // get_source_part
                switch (obj.Type)
                {
                    case "Procedure":
                    case "DataProvider":
                    case "Report":
                    case "MasterPage":
                    case "BC":
                    case "DataView":
                        ops.Add(ReadOp("get_source_part", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type }
                        }));
                        // get_part_content genérico (SourcePart)
                        ops.Add(ReadOp("get_part_content", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type },
                            { "partName", "SourcePart" }
                        }));
                        break;
                }

                // get_rules_part
                switch (obj.Type)
                {
                    case "Transaction":
                    case "WebPanel":
                    case "Panel":
                    case "DataSelector":
                    case "URLRewrite":
                        ops.Add(ReadOp("get_rules_part", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type }
                        }));
                        // get_part_content genérico (RulesPart)
                        ops.Add(ReadOp("get_part_content", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type },
                            { "partName", "RulesPart" }
                        }));
                        break;
                }

                // get_events_part
                switch (obj.Type)
                {
                    case "Transaction":
                    case "WebPanel":
                    case "Panel":
                        ops.Add(ReadOp("get_events_part", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type }
                        }));
                        break;
                }

                // get_variables_part (DataSelector excluido: VariablesPart no disponible en U14)
                switch (obj.Type)
                {
                    case "Procedure":
                    case "DataProvider":
                    case "Transaction":
                    case "WebPanel":
                    case "Panel":
                    case "MasterPage":
                    case "BC":
                        ops.Add(ReadOp("get_variables_part", obj.Name, obj.Type, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type }
                        }));
                        break;
                }

                // Transaction-specific
                if (obj.Type == "Transaction" || obj.Type == "BC")
                {
                    ops.Add(ReadOp("get_transaction_attributes", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name },
                        { "objectType", obj.Type }
                    }));
                    ops.Add(ReadOp("get_transaction_levels", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name },
                        { "objectType", obj.Type }
                    }));
                    ops.Add(ReadOp("table_manage_index", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name },
                        { "objectType", obj.Type },
                        { "action", "list" }
                    }));
                }

                // SDT
                if (obj.Type == "SDT")
                {
                    ops.Add(ReadOp("get_sdt_structure", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name }
                    }));
                    ops.Add(ReadOp("get_sdt_items", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name }
                    }));
                }

                // Domain
                if (obj.Type == "Domain")
                {
                    ops.Add(ReadOp("get_domain_values", obj.Name, obj.Type, new Dictionary<string, object>
                    {
                        { "objectName", obj.Name }
                    }));
                }
            }

            return ops;
        }

    }
}
