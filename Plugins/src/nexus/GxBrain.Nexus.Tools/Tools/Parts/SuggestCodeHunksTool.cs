using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Common.Diagnostics;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
#if !GX16
using ApiObj = Artech.Genexus.Common.Objects.API;
#endif
using GxBrain.Core.CodeHunks;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    // Tool EXCLUSIVA de agentes autónomos de fondo (ver GxBrainCoordinator.Agents.cs): propone
    // cambios puntuales anclados a texto EXACTO que ya existe en la part, en vez de exigir que el
    // LLM reescriba la part entera. Nunca activa código — cada hunk siempre queda insertado como
    // comentario atribuido (CodeHunkApplier), sin tocar ni una línea que no fue pedida.
    //
    // Reemplaza el uso de set_part_content para este caso puntual: pedirle al LLM que retranscriba
    // un archivo completo "sin cambiar nada" es una tarea donde falla reproduciendo literales
    // verbatim (bug real reproducido 2026-07-21) y además obligaba a comentar/duplicar el archivo
    // entero debajo del original.
    public class SuggestCodeHunksTool : KbToolBase
    {
        public override string Name => "suggest_code_hunks";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Propone una lista de cambios puntuales (agregar/reemplazar/eliminar) anclados a texto " +
            "EXACTO que ya existe en una part (SourcePart/RulesPart/EventsPart). Cada hunk queda " +
            "SIEMPRE insertado como comentario atribuido, nunca como código activo — no reescribe ni " +
            "duplica el resto de la part. Usar esta tool en vez de set_part_content/add_rule/add_event " +
            "para cualquier propuesta de un agente autónomo. Si la part de destino está VACÍA (objeto " +
            "recién creado, sin código todavía), insert_after/insert_before aceptan el anchor vacío o " +
            "ausente — el contenido se agrega comentado directo, sin anclar a nada. replace/delete no " +
            "aplican sobre una part vacía (no hay contenido que reemplazar ni eliminar) y se rechazan.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto a modificar"),
            Optional("objectType", "string", "Tipo del objeto GeneXus. Si se omite, se auto-detecta.", null),
            Required("partName", "string", "Part a modificar: SourcePart, RulesPart o EventsPart"),
            Required("agentName", "string", "Nombre del agente que propone el cambio (para atribuir el comentario)"),
            Required("hunks", "string",
                "Array JSON (como STRING, ej. \"[{...}, {...}]\") con la lista de cambios puntuales. " +
                "Cada item: {\"op\": \"insert_after\"|\"insert_before\"|\"replace\"|\"delete\", " +
                "\"anchor\": \"texto EXACTO de una o más líneas que YA existen en la part (relee la antes si no estás seguro)\", " +
                "\"content\": \"código nuevo a proponer (vacío en delete)\"}. " +
                "insert_after/insert_before agregan Content comentado junto al anchor sin tocarlo. " +
                "replace/delete dejan el anchor activo intacto y agregan una nota comentada al lado " +
                "(nunca se borra ni se reemplaza código activo). Si un anchor no matchea EXACTO (o " +
                "aparece más de una vez) el hunk se rechaza — no se adivina la posición. EXCEPCIÓN: " +
                "si la part de destino está VACÍA (sin código todavía), 'anchor' es OPCIONAL en " +
                "insert_after/insert_before — puede venir vacío o ausente, se ignora y el content se " +
                "agrega comentado directo. Con la part vacía, replace/delete siempre se rechazan " +
                "(no hay nada que reemplazar/eliminar). Con la part con contenido existente, el " +
                "anchor exacto sigue siendo obligatorio en todos los casos, sin excepción.")
        );

        // Escribe en la part: el estado previo es el contenido completo de la part antes del cambio.
        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");
            string part = GetString(parameters, "partName");

            var model = GetCurrentModel();
            var obj = model == null ? null : FindObject(model, name, type);
            if (obj == null) return null;
            var typeName = string.IsNullOrWhiteSpace(type) ? obj.TypeDescriptor?.Name ?? obj.Type.ToString() : type;
            if (ResolvePart(obj, part, typeName, name, out var previous, out _) != null) return null;

            return new UndoState(() =>
            {
                var current = FindObject(GetCurrentModel(), name, typeName);
                if (current == null) return ToolResult.Fail($"Objeto '{name}' no encontrado: no se repuso '{part}'.");
                var error = ResolvePart(current, part, typeName, name, out var now, out var writeBack);
                if (error != null) return error;
                if (string.Equals(now, previous, StringComparison.Ordinal))
                    return ToolResult.Ok(new { objectName = name, partName = part, restored = false });

                writeBack(previous ?? string.Empty);
                current.Save();
                return ToolResult.Ok(new { objectName = name, partName = part, restored = true });
            });
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name       = GetString(parameters, "objectName");
            string type       = GetString(parameters, "objectType");
            string part       = GetString(parameters, "partName");
            string agentName  = GetString(parameters, "agentName", "GxBrain");

            var hunks = ParseHunks(parameters, out var parseError);
            if (parseError != null) return ToolResult.Fail(parseError);

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, part);
                if (earlyValidation != null) return earlyValidation;
            }

            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, type);
                if (obj == null)
                {
                    var typeHint = string.IsNullOrWhiteSpace(type) ? string.Empty : $" ({type})";
                    return ToolResult.Fail($"Objeto '{name}'{typeHint} no encontrado en la KB.");
                }
                if (string.IsNullOrWhiteSpace(type))
                {
                    type = obj.TypeDescriptor?.Name ?? obj.Type.ToString();
                    var lateValidation = ValidatePart(type, part);
                    if (lateValidation != null) return lateValidation;
                }

                string currentContent;
                Action<string> writeBack;
                var partLookupError = ResolvePart(obj, part, type, name, out currentContent, out writeBack);
                if (partLookupError != null) return partLookupError;

                var newContent = CodeHunkApplier.Apply(currentContent, hunks, agentName, out var errors, out var duplicateCount);
                if (newContent == null)
                {
                    var detail = string.Join("\n", errors.Select(e =>
                        $"- anchor \"{Truncate(e.Hunk?.Anchor)}\": {e.Reason}"));

                    // El sufijo genérico ("usa texto EXACTO como anchor") solo aplica a errores de
                    // anclaje real (anchor vacío/no encontrado/ambiguo/superpuesto) contra una part
                    // CON contenido. Cuando el rechazo viene del camino de part vacía (replace/delete
                    // sobre RulesPart/EventsPart sin código), el Reason de CodeHunkApplier ya es
                    // autosuficiente y le dice al LLM qué operación usar en su lugar (menciona
                    // "insert_after"/"insert_before") — agregar igual el sufijo genérico contradice
                    // ese mensaje y puede reintroducir el loop de reintentos con un anchor inventado
                    // que este fix buscaba cerrar (hallazgo de QA, corrida
                    // 2026-07-23_172456_rediseno-suggest-code-hunks).
                    var needsAnchorHint = errors.Any(e =>
                        e.Reason == null ||
                        (!e.Reason.Contains("insert_after") && !e.Reason.Contains("insert_before")));
                    var suffix = needsAnchorHint
                        ? "\nReleé la part con la tool de lectura correspondiente y usa texto EXACTO como anchor."
                        : string.Empty;

                    return ToolResult.Fail(
                        "No se pudo aplicar la propuesta — uno o más hunks no matchearon:\n" + detail + suffix);
                }

                // Todos los hunks ya estaban propuestos (con el mismo contenido, sin importar qué
                // agente los dejó) — no hay nada nuevo que grabar. No tocar obj.Save() aquí evita un
                // Save() sin cambios reales y le avisa al llamador que esto era pura repetición.
                if (string.Equals(newContent, currentContent, StringComparison.Ordinal))
                    return ToolResult.Ok(new { objectName = name, partName = part, hunksApplied = 0, duplicates = duplicateCount });

                writeBack(newContent);
                obj.Save();
                var readError = ResolvePart(Reread(model, obj), part, type, name, out var savedContent, out _);
                if (readError != null) return readError;
                var diff = ReadBackText.Missing(part, newContent, savedContent);
                if (diff != null)
                    return ReadBackFailed($"la propuesta en '{type}:{name}' ({part})", diff,
                        () => { writeBack(currentContent ?? string.Empty); obj.Save(); });
                return ToolResult.Ok(new { objectName = name, partName = part, hunksApplied = hunks.Count - duplicateCount, duplicates = duplicateCount });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en suggest_code_hunks '{part}' de '{type}:{name}'.", ex);
                return ToolResult.Fail(BuildSaveError($"guardar sugerencia en '{type}:{name}' ({part})", ex));
            }
        }

        // Mismo mapeo part→acceso SDK que SetPartContentTool, factorizado en lectura + escritura
        // diferida (writeBack) para que el hunk se aplique sobre el contenido REAL antes de grabar.
        private ToolResult ResolvePart(KBObject obj, string part, string type, string name,
            out string currentContent, out Action<string> writeBack)
        {
            currentContent = null;
            writeBack = null;

            switch (part)
            {
                case GxPart.Source:
                    if (obj is DataProvider dp)
                    {
                        currentContent = dp.DataProviderSource.Source;
                        writeBack = c => dp.DataProviderSource.Source = c;
                    }
                    else
                    {
                        var procPart = obj.Parts.Get<ProcedurePart>();
                        if (procPart == null)
                            return ToolResult.Fail($"'{type}:{name}' no expone SourcePart accesible en este SDK.");
                        currentContent = procPart.Source;
                        writeBack = c => procPart.Source = c;
                    }
                    return null;

                case GxPart.Rules:
                    var rulesPart = obj.Parts.Get<RulesPart>();
                    if (rulesPart == null) return ToolResult.Fail($"'{type}:{name}' no expone RulesPart en este SDK.");
                    currentContent = rulesPart.Source;
                    writeBack = c => rulesPart.Source = c;
                    return null;

                case GxPart.Events:
                    var eventsPart = obj.Parts.Get<EventsPart>();
                    if (eventsPart == null) return ToolResult.Fail($"'{type}:{name}' no expone EventsPart en este SDK.");
                    currentContent = eventsPart.Source;
                    writeBack = c => eventsPart.Source = c;
                    return null;

                default:
                    return ToolResult.Fail($"suggest_code_hunks para '{part}' no está soportado. Solo: SourcePart, RulesPart, EventsPart.");
            }
        }

        private static List<CodeHunk> ParseHunks(IReadOnlyDictionary<string, object> parameters, out string error)
        {
            error = null;
            if (!parameters.TryGetValue("hunks", out var raw) || raw == null)
            {
                error = "Parámetro requerido faltante: 'hunks'.";
                return null;
            }

            try
            {
                var array = raw as JArray ?? JArray.Parse(raw.ToString());
                var result = new List<CodeHunk>();
                foreach (var item in array)
                {
                    result.Add(new CodeHunk
                    {
                        Op      = CodeHunk.ParseOp(item.Value<string>("op")),
                        Anchor  = item.Value<string>("anchor"),
                        Content = item.Value<string>("content")
                    });
                }
                if (result.Count == 0) error = "'hunks' vino vacío — hace falta al menos un cambio a proponer.";
                return result;
            }
            catch (Exception ex)
            {
                error = $"'hunks' no es un array JSON válido de {{op, anchor, content}}: {ex.Message}";
                return null;
            }
        }

        private static string Truncate(string s, int max = 120)
        {
            if (string.IsNullOrEmpty(s)) return "(vacío)";
            var oneLine = s.Replace("\r", "").Replace("\n", " ⏎ ");
            return oneLine.Length <= max ? oneLine : oneLine.Substring(0, max) + "...";
        }
    }
}
