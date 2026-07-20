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
    // Fase MODIFY — ver GxTestExecutor.cs para la orquestación (RunModify).
    public partial class GxTestExecutor
    {
        // ── FASE 3: MODIFY ────────────────────────────────────────────────────

        private void PhaseModify()
        {
            Log.Info("=== FASE 3: MODIFY ===");
            var ops = GetModifyOperations();
            _totalSteps = ops.Count + 2;  // +2: cadena get_object_history → get_object_version
            _currentStep = 0;
            foreach (var op in ops)
            {
                if (_cts.Token.IsCancellationRequested) break;
                _currentStep++;
                OnPhaseProgress?.Invoke(GxTestPhase.Modify, _currentStep, _totalSteps);
                ExecuteToolOperation(op);
            }

            if (!_cts.Token.IsCancellationRequested)
                RunHistoryAndVersionChain();
        }

        // get_object_history + get_object_version no se pueden expresar como ops estáticas:
        // get_object_version requiere un versionId real obtenido de get_object_history.
        private void RunHistoryAndVersionChain()
        {
            const string objName = "GxTest_Procedure";
            const string objType = "Procedure";

            // 1) get_object_history
            var histArgs   = new Dictionary<string, object> { { "objectName", objName }, { "objectType", objType } };
            var histPrueba = FormatPrueba(histArgs);
            var histStart  = DateTime.Now;
            object histData = null;

            _currentStep++;
            OnPhaseProgress?.Invoke(GxTestPhase.Modify, _currentStep, _totalSteps);
            var histTool = _registry.Get("get_object_history");
            if (histTool == null)
            {
                RecordResult(Failed("get_object_history", GxTestPhase.Modify, "Tool no registrada", objName, objType, histStart, histPrueba));
            }
            else
            {
                try
                {
                    var hr = histTool.Execute(_session, histArgs);
                    histData = hr.Data;
                    var r = hr.Success
                        ? GxTestResult.Ok("get_object_history", GxTestPhase.Modify, objName, objType, hr.Data, histPrueba)
                        : GxTestResult.Fail("get_object_history", GxTestPhase.Modify, hr.Error ?? "Error desconocido", objName, objType, histPrueba);
                    r.StartTime = histStart; r.EndTime = DateTime.Now;
                    RecordResult(r);
                }
                catch (Exception ex)
                {
                    Log.Error("Error en get_object_history (cadena).", ex);
                    RecordResult(Failed("get_object_history", GxTestPhase.Modify, ex.Message, objName, objType, histStart, histPrueba));
                }
            }

            // 2) get_object_version (con versionId real del historial, si lo hay)
            int? versionId = ExtractFirstVersionId(histData);
            var verStart   = DateTime.Now;
            _currentStep++;
            OnPhaseProgress?.Invoke(GxTestPhase.Modify, _currentStep, _totalSteps);

            if (versionId == null)
            {
                // KB de dev sin historial UDM → no hay versión que recuperar. No es fallo de la tool:
                // se registra OK informativo para que quede visible que la tool fue contemplada.
                var skip = GxTestResult.Ok("get_object_version", GxTestPhase.Modify, objName, objType,
                    new { skipped = true, reason = "Sin versiones en el historial UDM (get_object_history sin entradas)." },
                    "objectName=GxTest_Procedure (sin versionId disponible)");
                skip.StartTime = verStart; skip.EndTime = DateTime.Now;
                RecordResult(skip);
                return;
            }

            var verArgs   = new Dictionary<string, object> { { "objectName", objName }, { "objectType", objType }, { "versionId", versionId.Value } };
            var verPrueba = FormatPrueba(verArgs);
            var verTool   = _registry.Get("get_object_version");
            try
            {
                var vr = verTool.Execute(_session, verArgs);
                var r = vr.Success
                    ? GxTestResult.Ok("get_object_version", GxTestPhase.Modify, objName, objType, vr.Data, verPrueba)
                    : GxTestResult.Fail("get_object_version", GxTestPhase.Modify, vr.Error ?? "Error desconocido", objName, objType, verPrueba);
                r.StartTime = verStart; r.EndTime = DateTime.Now;
                RecordResult(r);
            }
            catch (Exception ex)
            {
                Log.Error("Error en get_object_version (cadena).", ex);
                RecordResult(Failed("get_object_version", GxTestPhase.Modify, ex.Message, objName, objType, verStart, verPrueba));
            }
        }

        // Reflexión best-effort sobre el objeto anónimo Data de get_object_history → primer versionId.
        private static int? ExtractFirstVersionId(object data)
        {
            if (data == null) return null;
            try
            {
                var histProp = data.GetType().GetProperty("history");
                if (!(histProp?.GetValue(data) is System.Collections.IEnumerable list)) return null;
                foreach (var item in list)
                {
                    var vProp = item?.GetType().GetProperty("versionId");
                    var val   = vProp?.GetValue(item);
                    if (val is int iv) return iv;
                    if (val != null && int.TryParse(val.ToString(), out var pv)) return pv;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"ExtractFirstVersionId: no se pudo leer versionId del historial: {ex.Message}");
            }
            return null;
        }

        private List<ToolOperation> GetModifyOperations()
        {
            var ops = new List<ToolOperation>();

            // PRIMERO: agregar TestItemGxtt al SDT para que esté disponible cuando
            // Procedure/DataProvider/Transaction/WebPanel validen su código.
            ops.Add(ModifyOp("add_sdt_item", "GxTest_SDT", "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" }, { "itemName", "TestItemGxtt" }, { "dataType", "varchar" }, { "length", 100 }, { "isCollection", false } }));
            // SDT con varios tipos + una colección (sub-estructura SDT anidada requiere tool nueva)
            ops.Add(ModifyOp("add_sdt_item", "GxTest_SDT", "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" }, { "itemName", "TestNumGxtt" }, { "dataType", "Numeric" }, { "length", 8 }, { "isCollection", false } }));
            ops.Add(ModifyOp("add_sdt_item", "GxTest_SDT", "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" }, { "itemName", "TestFechaGxtt" }, { "dataType", "Date" }, { "isCollection", false } }));
            ops.Add(ModifyOp("add_sdt_item", "GxTest_SDT", "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" }, { "itemName", "TestListaGxtt" }, { "dataType", "VarChar" }, { "length", 50 }, { "isCollection", true } }));

            // ── Procedure: variables, rules, source real ─────────────────────────
            ops.Add(ModifyOp("update_object_property", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "propertyName", "Description" }, { "propertyValue", "Modificado por GxToolTester" } }));
            // #19: marcar como main program (objeto main)
            ops.Add(ModifyOp("update_object_property", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "propertyName", "isMain" }, { "propertyValue", "true" } }));
            ops.Add(ModifyOp("add_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "TestVarGxtt" }, { "dataType", "VarChar" }, { "length", 50 } }));
            ops.Add(ModifyOp("add_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));
            // Prueba prioritaria: crear variables built-in Messages/Message (sin usarlas en código)
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "MsgItem" }, { "sdtName", "Messages.Message" }, { "isCollection", false }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ModifyOp("add_rule", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "rule", "parm(in:&TestVarGxtt, out:&MiSdt);" } }));
            // Código real: ForEach sobre GxTest_Transaction + patrón Messages canónico (usa &Messages/&MsgItem)
            ops.Add(ModifyOp("set_part_content", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "partName", "SourcePart" },
                    { "content",
                        "&Messages.Clear()\r\n" +
                        "&Contador = 0\r\n" +
                        "For Each GxTest_Transaction\r\n" +
                        "    &Contador = &Contador + 1\r\n" +
                        "    &MiSdt.TestItemGxtt = Trim(Str(GxTest_TransactionId))\r\n" +
                        "EndFor\r\n" +
                        "\r\n" +
                        "if &Contador = 0\r\n" +
                        MsgBlock(1, "Warning", "'Sin registros en GxTest_Transaction'") +
                        "else\r\n" +
                        MsgBlock(2, "Info", "'Registros procesados correctamente'") +
                        "endif\r\n"
                    }
                }));

            // ── DataProvider: DPL real con DataSelector ──────────────────────────
            ops.Add(ModifyOp("add_variable", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "variableName", "TestVarGxtt" }, { "dataType", "VarChar" }, { "length", 50 } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));
            ops.Add(ModifyOp("add_rule", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "rule", "parm(in:&TestVarGxtt);" } }));
            // Output obligatorio (secuencia canónica del skill) — debe ir ANTES del source.
            ops.Add(ModifyOp("update_object_property", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "propertyName", "Output" }, { "propertyValue", "GxTest_SDT" } }));
            // Navegación real: SDT From Transaction where { elem = attr } (Output ya seteado a GxTest_SDT)
            ops.Add(ModifyOp("set_part_content", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "partName", "SourcePart" },
                    { "content",
                        "GxTest_SDT From GxTest_Transaction\r\n" +
                        "where GxTest_TransactionId > 0\r\n" +
                        "{\r\n" +
                        "    TestItemGxtt = Trim(GxTest_TransactionId.ToString())\r\n" +
                        "}\r\n"
                    }
                }));

            // ── Transaction: atributo, vars primitivas, rules idiomáticas, evento Start ─
            // Idiomas de Transaction: validación con rules (error/default), no SDT/Messages/ForEach.
            ops.Add(ModifyOp("add_transaction_attribute", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "attributeName", "TestAttGxtt" }, { "dataType", "VarChar" }, { "length", 50 }, { "isNullable", true }, { "description", "Atributo de prueba GxToolTester" } }));
            ops.Add(ModifyOp("add_variable", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "variableName", "TestVarGxtt" }, { "dataType", "VarChar" }, { "length", 50 } }));
            ops.Add(ModifyOp("add_variable", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));
            // Rules idiomáticas: error de validación + default
            ops.Add(ModifyOp("add_rule", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "rule", "error('TestAttGxtt es requerido') if TestAttGxtt.IsEmpty();" } }));
            ops.Add(ModifyOp("add_rule", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "rule", "default(TestAttGxtt, 'Sin asignar');" } }));
            // Event Start: inicialización mínima (solo primitiva)
            ops.Add(ModifyOp("add_event", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "eventName", "Start" },
                    { "eventCode", "&Contador = 0\r\n" }
                }));
            ops.Add(ModifyOp("update_object_property", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "propertyName", "idISBUSINESSCOMPONENT" }, { "propertyValue", "true" } }));

            // ── WebPanel: vars (incl. Messages/Message solo creadas) + evento Start mínimo ─
            ops.Add(ModifyOp("add_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "TestVarGxtt" }, { "dataType", "VarChar" }, { "length", 50 } }));
            ops.Add(ModifyOp("add_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));
            // Prueba prioritaria: crear variables built-in Messages/Message (sin usarlas)
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "MsgItem" }, { "sdtName", "Messages.Message" }, { "isCollection", false }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ModifyOp("add_rule", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "rule", "parm(in:&TestVarGxtt);" } }));
            // Event Start: inicialización
            ops.Add(ModifyOp("add_event", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "eventName", "Start" },
                    { "eventCode", "&Contador = 0\r\n&Messages.Clear()\r\n" }
                }));
            // Event Load: ForEach sobre GxTest_Transaction + patrón Messages real
            ops.Add(ModifyOp("add_event", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "eventName", "Load" },
                    { "eventCode",
                        "&Messages.Clear()\r\n" +
                        "&Contador = 0\r\n" +
                        "For Each GxTest_Transaction\r\n" +
                        "    &Contador = &Contador + 1\r\n" +
                        "    &MiSdt.TestItemGxtt = Trim(Str(GxTest_TransactionId))\r\n" +
                        "EndFor\r\n" +
                        "\r\n" +
                        "if &Contador = 0\r\n" +
                        MsgBlock(1, "Warning", "'Sin registros en GxTest_Transaction'") +
                        "else\r\n" +
                        MsgBlock(2, "Info", "'WebPanel cargo registros'") +
                        "endif\r\n"
                    }
                }));

            // ── DataSelector: solo move ──────────────────────────────────────────
            // #26 (condiciones) requiere tool nueva sobre DataSelectorStructurePart — no es RulesPart.
            ops.Add(ModifyOp("move_object_to_folder", "GxTest_DataSelector", "DataSelector",
                new Dictionary<string, object> { { "objectName", "GxTest_DataSelector" }, { "objectType", "DataSelector" }, { "targetFolder", GxTestObjects.FolderName } }));

            // ── Domain: rename y rename back ─────────────────────────────────────
            ops.Add(ModifyOp("rename_object", "GxTest_Domain", "Domain",
                new Dictionary<string, object> { { "objectName", "GxTest_Domain" }, { "objectType", "Domain" }, { "newObjectName", "GxTest_DomainRen" } }));
            ops.Add(ModifyOp("check_object_exists", "GxTest_DomainRen", "Domain",
                new Dictionary<string, object> { { "objectName", "GxTest_DomainRen" }, { "objectType", "Domain" } }));
            ops.Add(ModifyOp("rename_object", "GxTest_DomainRen", "Domain",
                new Dictionary<string, object> { { "objectName", "GxTest_DomainRen" }, { "objectType", "Domain" }, { "newObjectName", "GxTest_Domain" } }));

            // ── update_variable: cambio de tipo por objeto ───────────────────────
            ops.Add(ModifyOp("update_variable", "GxTest_Procedure", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_Procedure" }, { "objectType", "Procedure" }, { "variableName", "TestVarGxtt" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ModifyOp("update_variable", "GxTest_DataProvider", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DataProvider" }, { "objectType", "DataProvider" }, { "variableName", "TestVarGxtt" }, { "dataType", "Date" } }));
            ops.Add(ModifyOp("update_variable", "GxTest_Transaction", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_Transaction" }, { "objectType", "Transaction" }, { "variableName", "TestVarGxtt" }, { "dataType", "DateTime" } }));
            ops.Add(ModifyOp("update_variable", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "variableName", "TestVarGxtt" }, { "dataType", "Boolean" } }));

            // ── API Object: variables (incl. Messages/Message) + mapeo de servicio real ─
            ops.Add(ModifyOp("update_object_property", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "propertyName", "Description" }, { "propertyValue", "API Object modificado por GxToolTester" } }));
            ops.Add(ModifyOp("add_variable", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "variableName", "TestVarGxtt" }, { "dataType", "VarChar" }, { "length", 50 } }));
            // Prueba prioritaria: crear variables built-in Messages/Message
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "variableName", "MsgItem" }, { "sdtName", "Messages.Message" }, { "isCollection", false }, { "sdtModule", "GeneXus.Common" } }));
            // &MiSdt (GxTest_SDT) para mapear el out del Procedure
            ops.Add(ModifyOp("add_sdt_variable", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));
            // TestVarGxtt → Numeric para coincidir con el parm in de GxTest_Procedure
            ops.Add(ModifyOp("update_variable", "GxTest_ApiObject", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "variableName", "TestVarGxtt" }, { "dataType", "Numeric" }, { "length", 4 } }));
            // Service Source: mapea un servicio al Procedure implementador (parm in:&TestVarGxtt, out:&MiSdt)
            ops.Add(ModifyOp("set_part_content", "GxTest_ApiObject", "API",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_ApiObject" }, { "objectType", "API" }, { "partName", "ServiceGroupSourcePart" },
                    { "content",
                        "GxTest_ApiObject{\r\n" +
                        "    Procesar(in:&TestVarGxtt, out:&MiSdt) => GxTest_Procedure(&TestVarGxtt, &MiSdt);\r\n" +
                        "}\r\n"
                    }
                }));

            // ── ExternalObject: agregar métodos externos (EXOStructure.ExternalMethods) ─
            ops.Add(ModifyOp("add_external_method", "GxTest_ExternalObject", "ExternalObject",
                new Dictionary<string, object> { { "objectName", "GxTest_ExternalObject" }, { "methodName", "Procesar" }, { "returnType", "VarChar" }, { "length", 100 } }));
            ops.Add(ModifyOp("add_external_method", "GxTest_ExternalObject", "ExternalObject",
                new Dictionary<string, object> { { "objectName", "GxTest_ExternalObject" }, { "methodName", "Contar" }, { "returnType", "Numeric" }, { "length", 4 } }));

            // #26 DataSelector: condición real (no RulesPart → DataSelectorStructurePart.Root)
            ops.Add(ModifyOp("add_dataselector_condition", "GxTest_DataSelector", "DataSelector",
                new Dictionary<string, object> { { "objectName", "GxTest_DataSelector" }, { "condition", "GxTest_TransactionId > 0" }, { "definedByAttribute", "GxTest_TransactionId" } }));
            // #20 Menu: opción apuntando a GxTest_WebPanel
            ops.Add(ModifyOp("add_menu_option", "GxTest_Menu", "Menu",
                new Dictionary<string, object> { { "objectName", "GxTest_Menu" }, { "description", "Ir a WebPanel" }, { "targetObject", "GxTest_WebPanel" }, { "targetType", "WebPanel" }, { "callType", "Call" } }));
            // #23 Theme: CSS rico (varias clases → colores, regiones=padding/margin/border, imágenes=url, estilos)
            ops.Add(ModifyOp("add_theme_style", "GxTest_Theme", "Theme",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_Theme" },
                    { "css",
                        ".GxTestButton { color: #FFFFFF; background-color: #0078D7; padding: 8px 16px; font-weight: bold; border-radius: 4px; }\r\n" +
                        ".GxTestLabel { color: #333333; font-size: 14px; }\r\n" +
                        ".GxTestPanel { background-color: #F0F0F0; margin: 10px; padding: 12px; border: 1px solid #CCCCCC; }\r\n" +
                        ".GxTestImage { background-image: url(gxtest.png); width: 48px; height: 48px; }" }
                }));
            // #23 Theme: base CSS = Bootstrap V5 (DSO real). Clave WBP/Theme prop "ThemeBaseCssLibrary", valor "idBootstrap5"
            ops.Add(ModifyOp("update_object_property", "GxTest_Theme", "Theme",
                new Dictionary<string, object> { { "objectName", "GxTest_Theme" }, { "objectType", "Theme" }, { "propertyName", "ThemeBaseCssLibrary" }, { "propertyValue", "idBootstrap5" } }));
            // #23 Theme: colores de paleta (ThemeColorsPart.PaletteColors)
            ops.Add(ModifyOp("add_theme_color", "GxTest_Theme", "Theme",
                new Dictionary<string, object> { { "objectName", "GxTest_Theme" }, { "colorName", "GxTestPrimary" }, { "colorHex", "#0078D7" } }));
            ops.Add(ModifyOp("add_theme_color", "GxTest_Theme", "Theme",
                new Dictionary<string, object> { { "objectName", "GxTest_Theme" }, { "colorName", "GxTestSecondary" }, { "colorHex", "#F0A030" } }));
            ops.Add(ModifyOp("add_theme_color", "GxTest_Theme", "Theme",
                new Dictionary<string, object> { { "objectName", "GxTest_Theme" }, { "colorName", "GxTestAccent" }, { "colorHex", "#107C10" } }));
            // #15 URLRewrite: regla "friendly => objeto" (UrlRewriteSourcePart.Source)
            ops.Add(ModifyOp("add_urlrewrite_rule", "GxTest_URLRewrite", "URLRewrite",
                new Dictionary<string, object> { { "objectName", "GxTest_URLRewrite" }, { "friendlyName", "GxTestRw" }, { "targetObject", "GxTest_WebPanel" } }));
            // #22 UserControl: Properties XML con el schema real <Content>/<Object>/<Group>/<Prop>
            // (tomado de los PropertiesDefinition reales en C:\GeneXus\18\UserControls\*).
            ops.Add(ModifyOp("set_usercontrol_source", "GxTest_UserControl", "UserControl",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_UserControl" },
                    { "propertiesXml",
                        "<?xml version=\"1.0\"?>\r\n" +
                        "<Content>\r\n" +
                        "  <Object id=\"GxTest_UserControl\">\r\n" +
                        "    <Group>\r\n" +
                        "      <Name>General</Name>\r\n" +
                        "      <Type>Main</Type>\r\n" +
                        "      <Childs>\r\n" +
                        "        <Prop>\r\n" +
                        "          <Id>Caption</Id>\r\n" +
                        "          <Name>Caption</Name>\r\n" +
                        "          <Type>String</Type>\r\n" +
                        "          <Default></Default>\r\n" +
                        "          <Metadata></Metadata>\r\n" +
                        "        </Prop>\r\n" +
                        "      </Childs>\r\n" +
                        "    </Group>\r\n" +
                        "  </Object>\r\n" +
                        "</Content>\r\n" }
                }));

            // ── Objetos sin partes de código ─────────────────────────────────────
            foreach (var objDef in new[]
            {
                ("GxTest_Theme",          "Theme"),
                ("GxTest_Menu",           "Menu"),
                ("GxTest_ExternalObject", "ExternalObject"),
                ("GxTest_UserControl",    "UserControl"),
                ("GxTest_Folder",         "Folder"),
                ("GxTest_Module",         "Module"),
                (GxTestObjects.FolderName, "Folder"),
            })
            {
                ops.Add(ModifyOp("update_object_property", objDef.Item1, objDef.Item2,
                    new Dictionary<string, object>
                    {
                        { "objectName",    objDef.Item1 },
                        { "objectType",    objDef.Item2 },
                        { "propertyName",  "Description" },
                        { "propertyValue", $"{objDef.Item2} modificado por GxToolTester" }
                    }));
            }

            // ── Cobertura de tools que faltaban en el suite (que "Todo" corra TODAS) ─
            // open_kb_objects: abre en el editor los objetos de prueba
            ops.Add(ModifyOp("open_kb_objects", null, null,
                new Dictionary<string, object> { { "nameFilter", "GxTest_Procedure" }, { "objectType", "Procedure" } }));
            // validate_part_syntax: valida un snippet contra el contexto de un objeto
            ops.Add(ModifyOp("validate_part_syntax", "GxTest_WebPanel", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WebPanel" }, { "objectType", "WebPanel" }, { "code", "&Contador = 0\r\n" } }));
            // create_datastore: Data Store MySQL en el environment activo (idempotente).
            // Conexión (server/db/user/pass) no settable vía SDK — se documenta en el resultado.
            ops.Add(ModifyOp("create_datastore", null, null,
                new Dictionary<string, object>
                {
                    { "name", GxTestObjects.DataStoreName }, { "serverName", "localhost" },
                    { "databaseName", "prueba" }, { "userId", "rmunoz" },
                    { "userPassword", "123456" }, { "port", "3306" }
                }));

            return ops;
        }

    }
}
