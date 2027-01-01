using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;

namespace GxBrain.Core.Validation
{
    /// <summary>
    /// R5: referencias a la KB en código (reglas, eventos, parts). Solo bloquea referencias inequívocas a un
    /// objeto/atributo que la KB confirma inexistente: For Each Trn, NoAccept/Default de un atributo y la
    /// invocación de un objeto (Proc.Call/Udp/Submit, Call(Proc)). Un "Nombre(" suelto puede ser cualquier
    /// función de GeneXus: solo genera aviso y decide la validación real.
    /// </summary>
    public static class CodeReferenceRule
    {
        private const string Rule = "R5";
        private const string Id = @"[^\W\d]\w*";
        private const RegexOptions Options = RegexOptions.Compiled | RegexOptions.IgnoreCase;

        // El lookbehind descarta métodos (tras '.') y variables ('&').
        private static readonly Regex NoAcceptRx = new Regex(@"(?<![\w.&])NoAccept\s*\(\s*(" + Id + @")\s*\)", Options);
        private static readonly Regex DefaultRx = new Regex(@"(?<![\w.&])Default\s*\(\s*(" + Id + @")\s*,", Options);
        // Misma línea: "For Each" sin base, seguido de otra sentencia, no debe tomarla como tabla.
        private static readonly Regex ForEachRx = new Regex(@"(?<![\w.&])For[ \t]+Each[ \t]+(" + Id + @")(?:\.\w+)*([ \t]+in\b)?", Options);
        private static readonly Regex MethodCallRx = new Regex(@"(?<![\w.&])((?:" + Id + @"\.)*" + Id + @")\.(?:Call|Udp|Submit)\s*\(", Options);
        private static readonly Regex FunctionCallRx = new Regex(@"(?<![\w.&])(?:Call|Udp|Submit)\s*\(\s*((?:" + Id + @"\.)*" + Id + @")\s*[,)]", Options);
        private static readonly Regex FunctionRx = new Regex(@"(?<![\w.&])(" + Id + @")\s*\(", Options);

        // Palabras que pueden seguir a "For Each" sin ser la transacción base.
        private static readonly HashSet<string> ForEachClauses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "where", "order", "when", "defined", "using", "unique", "blocking", "skip", "count", "selected", "line", "to"
        };

        public static void Check(PreValidationResult result, int idx, string toolName, string code,
            IGxToolsWrapper tools, SessionContext session,
            HashSet<string> planAttrs, HashSet<string> planObjects)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            code = GeneXusCodeSanitizer.Clean(code);

            foreach (Match m in NoAcceptRx.Matches(code))
                CheckAttribute(result, idx, toolName, m.Groups[1].Value, "NoAccept", tools, session, planAttrs, planObjects);
            foreach (Match m in DefaultRx.Matches(code))
                CheckAttribute(result, idx, toolName, m.Groups[1].Value, "Default", tools, session, planAttrs, planObjects);

            var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Match m in ForEachRx.Matches(code))
            {
                var id = m.Groups[1].Value;
                if (m.Groups[2].Success || ForEachClauses.Contains(id) || planObjects.Contains(id)) continue;
                var ex = ExistenceProbe.ObjectExists(tools, session, id);
                if (ex.State == Existence.NotExists)
                    Block(result, idx, toolName, $"La tabla/transacción '{id}' en For Each no existe en la KB.");
                else if (ex.State == Existence.Unknown)
                    PlanPreValidator.AddUnverified(result, idx, toolName, Rule, $"'{id}' en For Each", ex.Reason);
            }

            foreach (var rx in new[] { MethodCallRx, FunctionCallRx })
                foreach (Match m in rx.Matches(code))
                {
                    var qualified = m.Groups[1].Value;
                    var name = qualified.Substring(qualified.LastIndexOf('.') + 1);
                    if (planObjects.Contains(name) || planAttrs.Contains(name) || !reported.Add(name)) continue;
                    var ex = ExistenceProbe.AttributeOrIdExists(tools, session, name);
                    if (ex.State == Existence.NotExists)
                        Block(result, idx, toolName, $"El objeto invocado '{qualified}' no existe en la KB ni lo crea el plan.");
                    else if (ex.State == Existence.Unknown)
                        PlanPreValidator.AddUnverified(result, idx, toolName, Rule, $"el objeto invocado '{qualified}'", ex.Reason);
                }

            foreach (Match m in FunctionRx.Matches(code))
            {
                var func = m.Groups[1].Value;
                if (GeneXusBuiltins.IsKnown(func) || planObjects.Contains(func) || planAttrs.Contains(func)) continue;
                if (!reported.Add(func)) continue;
                var ex = ExistenceProbe.AttributeOrIdExists(tools, session, func);
                if (ex.State == Existence.Exists) continue;
                PlanPreValidator.AddUnverified(result, idx, toolName, Rule, $"la función/procedimiento '{func}'",
                    ex.Reason ?? "no está en la KB; puede ser una función de GeneXus");
            }
        }

        private static void CheckAttribute(PreValidationResult result, int idx, string toolName,
            string id, string clause, IGxToolsWrapper tools, SessionContext session,
            HashSet<string> planAttrs, HashSet<string> planObjects)
        {
            if (planAttrs.Contains(id) || planObjects.Contains(id)) return; // lo crea este mismo plan
            var ex = ExistenceProbe.AttributeOrIdExists(tools, session, id);
            if (ex.State == Existence.NotExists)
                Block(result, idx, toolName, $"'{id}' en {clause} no existe como atributo global ni como PK de una transacción.");
            else if (ex.State == Existence.Unknown)
                PlanPreValidator.AddUnverified(result, idx, toolName, Rule, $"'{id}' en {clause}", ex.Reason);
        }

        private static void Block(PreValidationResult result, int idx, string toolName, string issue)
            => result.Errors.Add(new PreValidationError { ActionIndex = idx, ToolName = toolName, Rule = Rule, Issue = issue, IsBlocking = true });
    }
}
