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
    // Fase COMPLEX — ver GxTestExecutor.cs para la orquestación (RunComplex).
    public partial class GxTestExecutor
    {
        // ── FASE COMPLEX ──────────────────────────────────────────────────────
        // Crea objetos complejos y ejercita todas las capacidades de cada tipo:
        // variables primitivas + SDT + Domain + Attribute, ForEach, DataSelector,
        // DataProvider call, rules complejas (error/msg/default), events múltiples.

        private void PhaseComplex()
        {
            Log.Info("=== FASE COMPLEX ===");
            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] === Fase Complex: creando objetos complejos ===");

            // Paso 1: Crear los objetos — trackear cuáles tuvieron éxito
            var createOps = GxTestObjects.Complex
                .Select(obj => new ToolOperation
                {
                    ToolName   = "create_object",
                    ObjectName = obj.Name,
                    ObjectType = obj.Type,
                    Phase      = GxTestPhase.Complex,
                    Args       = new Dictionary<string, object>
                    {
                        { "objectName", obj.Name },
                        { "objectType", obj.Type },
                        { "description", obj.Description }
                    }
                }).ToList();

            _totalSteps  = createOps.Count + GetComplexModifyOperations().Count;
            _currentStep = 0;

            // Registro de objetos creados exitosamente — garantía de orden
            var createdOk = new System.Collections.Generic.HashSet<string>(
                System.StringComparer.OrdinalIgnoreCase);

            foreach (var op in createOps)
            {
                if (_cts.Token.IsCancellationRequested) return;
                _currentStep++;
                OnPhaseProgress?.Invoke(GxTestPhase.Complex, _currentStep, _totalSteps);
                var start  = DateTime.Now;
                var prueba = FormatPrueba(op.Args);
                var tool   = _registry.Get(op.ToolName);
                if (tool == null)
                {
                    RecordResult(Failed(op.ToolName, GxTestPhase.Complex,
                        $"Tool '{op.ToolName}' no encontrada", op.ObjectName, op.ObjectType, start, prueba));
                    continue;
                }
                try
                {
                    var r = tool.Execute(_session, op.Args);
                    RecordResult(r.Success
                        ? GxTestResult.Ok(op.ToolName, GxTestPhase.Complex, op.ObjectName, op.ObjectType, r.Data, prueba)
                        : GxTestResult.Fail(op.ToolName, GxTestPhase.Complex,
                            r.Error ?? "create null data", op.ObjectName, op.ObjectType, prueba));
                    if (r.Success)
                    {
                        _report.CreatedObjects.Add($"{op.ObjectName} ({op.ObjectType}) [complex]");
                        createdOk.Add(op.ObjectName);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"Complex create {op.ObjectName}", ex);
                    RecordResult(Failed(op.ToolName, GxTestPhase.Complex, ex.Message, op.ObjectName, op.ObjectType, start, prueba));
                }
            }

            // Paso 2: Operaciones de modificación — skip automático si create falló
            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] === Fase Complex: operaciones de escritura ===");
            foreach (var op in GetComplexModifyOperations())
            {
                if (_cts.Token.IsCancellationRequested) return;
                _currentStep++;
                OnPhaseProgress?.Invoke(GxTestPhase.Complex, _currentStep, _totalSteps);

                // Garantía de orden: no ejecutar sobre objeto cuyo create falló
                if (op.ObjectName != null && !createdOk.Contains(op.ObjectName))
                {
                    var msg = $"SKIP {op.ToolName}({op.ObjectName}) — create_object falló, operación omitida.";
                    Log.Warn(msg);
                    OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {msg}");
                    continue;
                }

                ExecuteToolOperation(op);
            }

            // NO se hace cleanup al final: los objetos complejos quedan en la KB para inspección.
            // El cleanup corre al INICIO de RunComplex (elimina los de la corrida anterior).
            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] === Fase Complex: objetos creados quedan en la KB para revisión ===");
        }

        private List<ToolOperation> GetComplexModifyOperations()
        {
            var ops = new List<ToolOperation>();

            // ── GxTest_PrcComplex: Procedure con todas las variantes ──────────

            // Variables primitivas
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Filtro" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Nombre" }, { "dataType", "VarChar" }, { "length", 100 } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Fecha" }, { "dataType", "Date" } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "FechaHora" }, { "dataType", "DateTime" } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Activo" }, { "dataType", "Boolean" } }));
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "UniqueId" }, { "dataType", "GUID" } }));

            // Variable basada en Domain de prueba
            ops.Add(ComplexOp("add_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "ValDomain" }, { "basedOnDomain", "GxTest_Domain" } }));

            // Variable basada en SDT de la KB (GxTest_SDT)
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));

            // Variables built-in Messages/Message (con módulo GeneXus.Common)
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "MsgItem" }, { "sdtName", "Messages.Message" }, { "isCollection", false }, { "sdtModule", "GeneXus.Common" } }));
            // #27: variable de tipo Business Component (GxTest_Transaction es BC desde la fase ALL)
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "variableName", "BcTrn" }, { "sdtName", "GxTest_Transaction" }, { "isCollection", false } }));

            // Procedure implementador: in:&Filtro, out:&Messages (lo usa también el API complejo)
            ops.Add(ComplexOp("add_rule", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "rule", "parm(in:&Filtro, out:&Messages);" } }));

            // Código real: ForEach sobre GxTest_Transaction + patrón Messages canónico (new()/MessageTypes/Add)
            ops.Add(ComplexOp("set_part_content", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_PrcComplex" },
                    { "objectType", "Procedure" },
                    { "partName",   "SourcePart" },
                    { "content",
                        "&Messages.Clear()\r\n" +
                        "&Contador = 0\r\n" +
                        "For Each GxTest_Transaction\r\n" +
                        "    Where GxTest_TransactionId > &Filtro\r\n" +
                        "    &Contador = &Contador + 1\r\n" +
                        "    &MiSdt.TestItemGxtt = Trim(Str(GxTest_TransactionId))\r\n" +
                        "EndFor\r\n" +
                        "\r\n" +
                        "if &Contador = 0\r\n" +
                        MsgBlock(1, "Warning", "'Sin registros para el filtro indicado'") +
                        "else\r\n" +
                        MsgBlock(2, "Info", "'Se procesaron los registros encontrados'") +
                        "endif\r\n" +
                        "\r\n" +
                        "// Uso de Business Component (GxTest_Transaction es BC)\r\n" +
                        "&BcTrn = new()\r\n" +
                        "&BcTrn.GxTest_TransactionId = &Filtro\r\n" +
                        "if &BcTrn.Load()\r\n" +
                        "    &Contador = &Contador + 1\r\n" +
                        "endif\r\n"
                    }
                }));

            // ── GxTest_WbpComplex: WebPanel que llama al Procedure complejo ──────

            ops.Add(ComplexOp("add_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));
            // Filtro Numeric para coincidir con el parm in:&Filtro de GxTest_PrcComplex
            ops.Add(ComplexOp("add_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "Filtro" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ComplexOp("add_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "Activo" }, { "dataType", "Boolean" } }));

            ops.Add(ComplexOp("add_sdt_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "MiSdt" }, { "sdtName", "GxTest_SDT" }, { "isCollection", false } }));
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "MsgItem" }, { "sdtName", "Messages.Message" }, { "isCollection", false }, { "sdtModule", "GeneXus.Common" } }));

            // Event Start: inicialización de estado
            ops.Add(ComplexOp("add_event", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "eventName", "Start" },
                    { "eventCode",
                        "&Contador = 0\r\n" +
                        "&Activo   = true\r\n" +
                        "&Messages.Clear()\r\n"
                    }
                }));

            // Event Load: delega la lógica al Procedure complejo (coherencia entre objetos)
            ops.Add(ComplexOp("add_event", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "eventName", "Load" },
                    { "eventCode",
                        "&Messages.Clear()\r\n" +
                        "GxTest_PrcComplex(&Filtro, &Messages)\r\n" +
                        "&Contador = &Messages.Count\r\n"
                    }
                }));

            // Event BuscarClick: validación de entrada con patrón Messages canónico
            ops.Add(ComplexOp("add_event", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "eventName", "BuscarClick" },
                    { "eventCode",
                        "&Messages.Clear()\r\n" +
                        "if &Filtro <= 0\r\n" +
                        MsgBlock(1, "Error", "'El filtro debe ser mayor a cero'") +
                        "else\r\n" +
                        "    GxTest_PrcComplex(&Filtro, &Messages)\r\n" +
                        "endif\r\n"
                    }
                }));

            ops.Add(ComplexOp("add_rule", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "rule", "parm(in:&Filtro);" } }));
            // Aplicar el DSO/Theme GxTest_Theme al WebPanel (propiedad WBP.Theme = "Theme")
            ops.Add(ComplexOp("update_object_property", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "propertyName", "Theme" }, { "propertyValue", "GxTest_Theme" } }));
            // Diseño que USA el DSO: form con un textblock que referencia la clase del Theme (GxTestButton)
            ops.Add(ComplexOp("set_webform_content", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" },
                    { "content",
                        "<GxMultiForm rootId=\"1\" version=\"html:15.0.0;layout:17.11.0\">" +
                        "<Form id=\"1\" type=\"layout\"><detail><layout>" +
                        "<table controlName=\"GxTestTable\" tableType=\"Responsive\" responsiveSizes=\"[]\">" +
                        "<row><cell><textblock controlName=\"GxTestText\" class=\"GxTestButton\" caption=\"GxBrain DSO Test\" /></cell></row>" +
                        "</table></layout></detail></Form></GxMultiForm>" }
                }));

            // ── GxTest_TrnComplex: Transaction con atributos multi-tipo ─────

            // Atributos de distintos tipos
            ops.Add(ComplexOp("add_transaction_attribute", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "attributeName", "TrnCId" }, { "dataType", "Numeric" }, { "length", 4 }, { "isNullable", false }, { "description", "Clave primaria" } }));
            ops.Add(ComplexOp("add_transaction_attribute", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "attributeName", "TrnCNombre" }, { "dataType", "VarChar" }, { "length", 100 }, { "isNullable", true }, { "description", "Nombre" } }));
            ops.Add(ComplexOp("add_transaction_attribute", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "attributeName", "TrnCFecha" }, { "dataType", "Date" }, { "isNullable", true }, { "description", "Fecha" } }));
            ops.Add(ComplexOp("add_transaction_attribute", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "attributeName", "TrnCActivo" }, { "dataType", "Boolean" }, { "isNullable", true }, { "description", "Activo" } }));
            // FK: agregar el PK de GxTest_Transaction (atributo ya existente) → relación 1:N entre Trns
            ops.Add(ComplexOp("add_transaction_attribute", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "attributeName", "GxTest_TransactionId" }, { "isNullable", true }, { "description", "FK a GxTest_Transaction" } }));

            // #13: sub-nivel (relación 1:N) con atributo clave propio
            ops.Add(ComplexOp("add_transaction_level", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "levelName", "Detalle" }, { "keyAttributeName", "TrnCDetId" }, { "dataType", "Numeric" }, { "length", 4 }, { "description", "Clave del sub-nivel Detalle" } }));

            // Variable primitiva (la Transaction valida con rules, no con SDT/Messages)
            ops.Add(ComplexOp("add_variable", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 4 } }));

            // Rules idiomáticas: error, default, noaccept
            ops.Add(ComplexOp("add_rule", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "rule", "error('Nombre es requerido') if TrnCNombre.IsEmpty();" } }));
            ops.Add(ComplexOp("add_rule", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "rule", "default(TrnCActivo, true);" } }));
            ops.Add(ComplexOp("add_rule", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "rule", "noaccept(TrnCId);" } }));

            // Event Start: inicialización mínima (solo primitiva)
            ops.Add(ComplexOp("add_event", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "eventName", "Start" },
                    { "eventCode", "&Contador = 0\r\n" }
                }));

            // Event After Trn: mensaje informativo (idioma de Transaction)
            ops.Add(ComplexOp("add_event", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "eventName", "After Trn" },
                    { "eventCode", "msg('Transaccion procesada: ' + Trim(TrnCNombre))\r\n" }
                }));

            // Activar como Business Component
            ops.Add(ComplexOp("update_object_property", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "propertyName", "idISBUSINESSCOMPONENT" }, { "propertyValue", "true" } }));

            // ── GxTest_DpComplex: DataProvider con Output a SDT + navegación de Transaction ─
            ops.Add(ComplexOp("add_variable", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" }, { "variableName", "Filtro" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ComplexOp("add_rule", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" }, { "rule", "parm(in:&Filtro);" } }));
            // Output obligatorio (secuencia canónica del skill) — ANTES del source
            ops.Add(ComplexOp("update_object_property", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" }, { "propertyName", "Output" }, { "propertyValue", "GxTest_SDT" } }));
            // Sintaxis Group real: SDT From Transaction where { elem = attr }
            ops.Add(ComplexOp("set_part_content", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_DpComplex" },
                    { "objectType", "DataProvider" },
                    { "partName",   "SourcePart" },
                    { "content",
                        "GxTest_SDT From GxTest_Transaction\r\n" +
                        "where GxTest_TransactionId > &Filtro\r\n" +
                        "{\r\n" +
                        "    TestItemGxtt = Trim(GxTest_TransactionId.ToString())\r\n" +
                        "}\r\n"
                    }
                }));

            // ── GxTest_ApiComplex: Service Source mapea un servicio al Procedure implementador ─
            ops.Add(ComplexOp("add_variable", "GxTest_ApiComplex", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiComplex" }, { "objectType", "API" }, { "variableName", "Filtro" }, { "dataType", "Numeric" }, { "length", 4 } }));
            ops.Add(ComplexOp("add_sdt_variable", "GxTest_ApiComplex", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiComplex" }, { "objectType", "API" }, { "variableName", "Messages" }, { "sdtName", "Messages" }, { "isCollection", true }, { "sdtModule", "GeneXus.Common" } }));
            // Mapeo de servicio (idioma de API): Servicio(in,out) => Proc(); — sin queries directas
            ops.Add(ComplexOp("set_part_content", "GxTest_ApiComplex", "API",
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_ApiComplex" },
                    { "objectType", "API" },
                    { "partName",   "ServiceGroupSourcePart" },
                    { "content",
                        "GxTest_ApiComplex{\r\n" +
                        "    Procesar(in:&Filtro, out:&Messages) => GxTest_PrcComplex(&Filtro, &Messages);\r\n" +
                        "}\r\n"
                    }
                }));

            // ── Cobertura amplia de tools sobre los objetos complejos (lectura/nav/sdt/trn) ─
            // Lectura de Parts
            ops.Add(ComplexOp("get_variables_part", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" } }));
            ops.Add(ComplexOp("get_source_part", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" } }));
            ops.Add(ComplexOp("get_rules_part", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" } }));
            ops.Add(ComplexOp("get_events_part", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" } }));
            ops.Add(ComplexOp("get_source_part", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" } }));
            ops.Add(ComplexOp("get_part_content", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" }, { "partName", "SourcePart" } }));
            // Navegación / contexto
            ops.Add(ComplexOp("get_object_context", "GxTest_PrcComplex", "Procedure",
                new Dictionary<string, object> { { "objectName", "GxTest_PrcComplex" }, { "objectType", "Procedure" } }));
            ops.Add(ComplexOp("get_object_properties", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" } }));
            ops.Add(ComplexOp("check_object_exists", "GxTest_ApiComplex", "API",
                new Dictionary<string, object> { { "objectName", "GxTest_ApiComplex" }, { "objectType", "API" } }));
            ops.Add(ComplexOp("get_object_type", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" } }));
            // Transaction-specific
            ops.Add(ComplexOp("get_transaction_attributes", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" } }));
            ops.Add(ComplexOp("get_transaction_levels", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" } }));
            // #25: crear un índice real sobre TrnCNombre (table_manage_index create ya implementado)
            ops.Add(ComplexOp("table_manage_index", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "action", "create" }, { "indexName", "IGXTESTTRNCNOMBRE" }, { "columns", "TrnCNombre" }, { "isUnique", false } }));
            ops.Add(ComplexOp("table_manage_index", "GxTest_TrnComplex", "Transaction",
                new Dictionary<string, object> { { "objectName", "GxTest_TrnComplex" }, { "objectType", "Transaction" }, { "action", "list" } }));
            // Tools globales / sobre objetos de All → ObjectName=null para no ser saltadas por el gate
            ops.Add(ComplexOp("get_available_parts", null, "DataProvider",
                new Dictionary<string, object> { { "objectType", "DataProvider" } }));
            ops.Add(ComplexOp("search_kb_objects", null, null,
                new Dictionary<string, object> { { "nameFilter", "GxTest_" } }));
            ops.Add(ComplexOp("list_objects_by_type", null, null,
                new Dictionary<string, object> { { "objectType", "Procedure" } }));
            ops.Add(ComplexOp("get_sdt_structure", null, "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" } }));
            ops.Add(ComplexOp("get_sdt_items", null, "SDT",
                new Dictionary<string, object> { { "objectName", "GxTest_SDT" } }));
            ops.Add(ComplexOp("get_domain_values", null, "Domain",
                new Dictionary<string, object> { { "objectName", "GxTest_Domain" } }));

            // ── Edición adicional: update_variable, rename (+ back), move ──────────
            ops.Add(ComplexOp("update_variable", "GxTest_WbpComplex", "WebPanel",
                new Dictionary<string, object> { { "objectName", "GxTest_WbpComplex" }, { "objectType", "WebPanel" }, { "variableName", "Contador" }, { "dataType", "Numeric" }, { "length", 8 } }));
            // rename DpComplex → ...Ren → back (rename-back con ObjectName=null para evitar el gate)
            ops.Add(ComplexOp("rename_object", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" }, { "newObjectName", "GxTest_DpComplexRen" } }));
            ops.Add(ComplexOp("rename_object", null, "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplexRen" }, { "objectType", "DataProvider" }, { "newObjectName", "GxTest_DpComplex" } }));
            ops.Add(ComplexOp("move_object_to_folder", "GxTest_DpComplex", "DataProvider",
                new Dictionary<string, object> { { "objectName", "GxTest_DpComplex" }, { "objectType", "DataProvider" }, { "targetFolder", GxTestObjects.FolderName } }));

            // ── XPZ: cobertura completa (export specs + por-tipo, read full + filtrado, ─
            //    import full + filtrado, refs, open). Paths terminan en _<14 dígitos> para
            //    que el tool NO agregue timestamp (ApplyTimestamp respeta ese sufijo) y así
            //    poder encadenar read/import/open sobre el mismo archivo.
            string tmp     = System.IO.Path.GetTempPath();
            string xpzAll  = System.IO.Path.Combine(tmp, "gxtest_cpx_all_00000000000001.xpz");
            string xpzProc = System.IO.Path.Combine(tmp, "gxtest_cpx_proc_00000000000002.xpz");
            string xpzRefs = System.IO.Path.Combine(tmp, "gxtest_cpx_refs_00000000000003.xpz");

            // 1) Export mezclado (objectSpecs) de los 5 objetos complejos
            ops.Add(ComplexOp("export_objects_xpz", null, null,
                new Dictionary<string, object>
                {
                    { "objectSpecs", "GxTest_PrcComplex:Procedure,GxTest_WbpComplex:WebPanel,GxTest_TrnComplex:Transaction,GxTest_DpComplex:DataProvider,GxTest_ApiComplex:API" },
                    { "filePath", xpzAll }
                }));
            // 2) Lectura del XPZ exportado
            ops.Add(ComplexOp("read_xpz", null, null,
                new Dictionary<string, object> { { "filePath", xpzAll } }));
            // 3) Abrir en el editor los objetos del XPZ que existen en la KB
            ops.Add(ComplexOp("open_xpz_objects", null, null,
                new Dictionary<string, object> { { "filePath", xpzAll } }));
            // 4) Import con overwrite (los objetos ya existen → se sobreescriben)
            ops.Add(ComplexOp("import_xpz", null, null,
                new Dictionary<string, object> { { "filePath", xpzAll }, { "overwrite", true } }));

            // 5) Export FILTRADO por tipo (solo el Procedure)
            ops.Add(ComplexOp("export_objects_xpz", null, null,
                new Dictionary<string, object>
                {
                    { "objectType", "Procedure" }, { "objectNames", "GxTest_PrcComplex" },
                    { "filePath", xpzProc }
                }));
            // 6) Lectura filtrada (solo el Procedure)
            ops.Add(ComplexOp("read_xpz", null, null,
                new Dictionary<string, object> { { "filePath", xpzProc } }));
            // 7) Import filtrado con overwrite
            ops.Add(ComplexOp("import_xpz", null, null,
                new Dictionary<string, object> { { "filePath", xpzProc }, { "overwrite", true } }));

            // 8) Export de referencias (API + lo que llama → GxTest_PrcComplex)
            ops.Add(ComplexOp("export_refs_xpz", null, null,
                new Dictionary<string, object>
                {
                    { "objectName", "GxTest_ApiComplex" }, { "objectType", "API" },
                    { "direction", "calls" }, { "filePath", xpzRefs }
                }));
            // 9) Lectura del XPZ de referencias
            ops.Add(ComplexOp("read_xpz", null, null,
                new Dictionary<string, object> { { "filePath", xpzRefs } }));

            return ops;
        }

        // Patrón canónico de Messages: new() → Id → Type → Description → Add().
        // descExpr es una expresión GeneXus (literal entre comillas o concatenación).
        private static string MsgBlock(int id, string msgType, string descExpr)
            => "&MsgItem = new()\r\n" +
               $"&MsgItem.Id          = !\"MSG-{id}\"\r\n" +
               $"&MsgItem.Type        = MessageTypes.{msgType}\r\n" +
               $"&MsgItem.Description = {descExpr}\r\n" +
               "&Messages.Add(&MsgItem)\r\n";

    }
}
