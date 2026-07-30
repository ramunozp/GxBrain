using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GxBrain.Core.Validation
{
    // Validador de dominio puro (sin SDK, sin estado) para código GeneXus que un agente autónomo
    // propone antes de comentarlo (ver GxBrainCoordinator.Agents.cs, ValidateAgentProposedCode).
    // Causa raíz que este validador ataja (03_arquitecto_specs.json, problema_2, corrida
    // 2026-07-23_222309): el código propuesto llega SIEMPRE comentado al único chequeo disponible
    // (obj.Save() en el camino legado) o no pasa por ningún validador (suggest_code_hunks) — el
    // parser de GeneXus nunca ve una sentencia real que validar porque ya es texto libre ('//').
    // Este validador corre ANTES de comentar, sobre el contenido ACTIVO hipotético (ver
    // CodeHunkApplier.BuildActivePreview), como complemento textual al parser real
    // (ValidatePartSyntaxTool, que sigue siendo la fuente autoritativa para lo que esta heurística
    // no puede confirmar con certeza — ver R3 más abajo).
    public static class AgentCodeDomainValidator
    {
        // Apertura de evento GeneXus: "Event 'NombreEvento'" o "Event NombreEvento" (sin comillas).
        private static readonly Regex EventOpenRegex = new Regex(
            @"^\s*Event\s+'?([A-Za-z_][\w\.]*)'?\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Límite de palabra real (no matchea 'NewValue', 'Renewal', etc.) — comando 'New'/'EndNew'.
        private static readonly Regex NewCommandRegex = new Regex(
            @"(?<![\w])(New|EndNew)(?![\w])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex ForEachOpenRegex = new Regex(
            @"(?<![\w])For\s+Each(?![\w])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex WhereOrOrderRegex = new Regex(
            @"(?<![\w])(Where|Order)(?![\w])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // R4: encabezado de un Event, capturando el nombre completo tras "Event " (incluye nombres
        // de dos palabras como "After Trn" y comillas simples/dobles) — regex NUEVO y separado de
        // EventOpenRegex (que no captura ninguno de esos dos casos), para no alterar R1.
        private static readonly Regex EventHeaderRegex = new Regex(
            @"^\s*Event\s+(.+?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Lista cerrada de eventos del sistema de una Transaction (normalizada sin espacios),
        // verificada contra docs.genexus.com por el Researcher (wiki 8042 "Events in Transactions"
        // y wiki 8045 "After Trn Event") — 03_arquitecto_specs.json, problema_4, fix_4b.
        private static readonly HashSet<string> TransactionSystemEvents = new HashSet<string>(
            new[] { "Start", "AfterTrn", "Exit", "TrackContext", "OnMessage", "Insert", "Update", "Delete" },
            StringComparer.OrdinalIgnoreCase);

        // Eventos de disparo de una Rule (sufijo "on <evento>;") — NUNCA son nombres de Event
        // válidos; verificado contra docs.genexus.com (wiki 8283 "Before Action Triggering events").
        private static readonly HashSet<string> RuleTriggeringEvents = new HashSet<string>(
            new[]
            {
                "BeforeInsert", "AfterInsert", "BeforeUpdate", "AfterUpdate", "BeforeDelete", "AfterDelete",
                "BeforeComplete", "AfterComplete", "BeforeValidate", "AfterValidate"
            },
            StringComparer.OrdinalIgnoreCase);

        private static readonly Regex WhitespaceRegex = new Regex(@"\s+", RegexOptions.Compiled);

        /// <summary>
        /// Analiza <paramref name="activeContent"/> (código GeneXus ACTIVO, no comentado) y devuelve
        /// la lista de violaciones de dominio encontradas (vacía si no hay ninguna). No toca la KB
        /// ni el SDK — análisis de texto puro.
        /// </summary>
        public static IReadOnlyList<string> Validate(string activeContent, string objectType, string partName)
        {
            var violations = new List<string>();
            if (string.IsNullOrWhiteSpace(activeContent)) return violations;

            var activeLines = GetActiveLines(activeContent);

            ValidateDuplicateEvents(activeLines, violations);

            bool isTransactionEvents = string.Equals(objectType, "Transaction", StringComparison.OrdinalIgnoreCase)
                && string.Equals(partName, "EventsPart", StringComparison.OrdinalIgnoreCase);
            if (isTransactionEvents)
            {
                ValidateNewInTransaction(activeLines, violations);
                ValidateForEachInTransaction(activeLines, violations);
                ValidateEventNames(activeLines, violations);
            }

            return violations;
        }

        // Solo líneas ACTIVAS (ignora cualquier línea que ya sea un comentario '//') — el propósito
        // de este validador es evaluar el código COMO SI se descomentara, nunca lo que ya está
        // inerte.
        private static List<string> GetActiveLines(string content)
        {
            return content.Replace("\r\n", "\n").Split('\n')
                .Where(l => !l.TrimStart().StartsWith("//"))
                .ToList();
        }

        // R1: dos o más bloques 'Event NombreX' con el mismo nombre en código activo — aplica a
        // EventsPart de cualquier tipo de objeto, no solo Transaction.
        private static void ValidateDuplicateEvents(List<string> activeLines, List<string> violations)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in activeLines)
            {
                var m = EventOpenRegex.Match(line);
                if (!m.Success) continue;
                var eventName = m.Groups[1].Value.Trim();
                if (!seen.Add(eventName))
                    violations.Add($"Evento '{eventName}' duplicado — ya existe un bloque Event activo con ese nombre.");
            }
        }

        // R2: 'New'/'EndNew' en un evento de Transaction. Confirmado explícito por docs.genexus.com
        // ("New command": scope = Procedure object; "not even for the Transaction object") — ver
        // 02_researcher_findings.md, Ampliación Punto A, Fuente 4.
        private static void ValidateNewInTransaction(List<string> activeLines, List<string> violations)
        {
            foreach (var line in activeLines)
            {
                var codeOnly = StripStringLiterals(line);
                if (NewCommandRegex.IsMatch(codeOnly))
                {
                    violations.Add(
                        "Comando 'New'/'EndNew' detectado en código activo de un evento de Transaction — " +
                        "no soportado (docs.genexus.com, 'New command': scope Procedure object, " +
                        "\"not even for the Transaction object\").");
                    return; // un solo aviso alcanza, no repetir por cada línea
                }
            }
        }

        // R3: 'For Each' de acceso a tabla base (no el For Each anidado de niveles, que SÍ es válido
        // en Transaction — misma forma textual "For Each <identificador>", sin distinción confiable
        // por nombre desde un validador de texto puro sin acceso a la KB). Conservador A PROPÓSITO
        // (ver 03_arquitecto_specs.json, problema_2, R3): solo se marca la señal INEQUÍVOCA de
        // acceso a datos — una cláusula Where/Order en la MISMA línea de apertura, que el For Each
        // de niveles anidados nunca lleva (es solo "For Each Objeto" / "For Each Objeto.Nivel", sin
        // cláusulas). Ante cualquier otro caso, NO se marca — el parser real (ValidateData) es la
        // red primaria para lo que esta heurística no puede confirmar con certeza (el Researcher
        // marcó esta regla como "fuertemente implícita", no 100% explícita en la documentación
        // oficial).
        private static void ValidateForEachInTransaction(List<string> activeLines, List<string> violations)
        {
            foreach (var line in activeLines)
            {
                var codeOnly = StripStringLiterals(line);
                if (!ForEachOpenRegex.IsMatch(codeOnly)) continue;
                if (WhereOrOrderRegex.IsMatch(codeOnly))
                {
                    violations.Add(
                        "Comando 'For Each' con cláusula Where/Order (acceso a tabla base) detectado en código " +
                        "activo de un evento de Transaction — For Each solo válido en Procedure Source, Web/Work/" +
                        "Panel Events y Subroutines (docs.genexus.com, 'For each command'); el For Each anidado " +
                        "de niveles (válido en Transaction) no lleva estas cláusulas.");
                    return;
                }
            }
        }

        // R4: nombre de un Event de Transaction contra la lista cerrada de eventos del sistema.
        // Causa raíz confirmada (03_arquitecto_specs.json, problema_4): el RAG del propio proyecto
        // enseñaba "Event AfterInsert"/"Trigger AfterInsert" como sintaxis válida, y nada en el
        // pipeline validaba el nombre de un evento propuesto contra el tipo de objeto — ni para
        // objetos nuevos (donde validate_part_syntax no puede correr). Distingue evento CUSTOM
        // (nombre entre comillas => siempre permitido) y evento de CONTROL (nombre con punto, ej.
        // Grid1.Load => siempre permitido) de un nombre de evento de SISTEMA (sin comillas, sin
        // punto), que debe pertenecer a la lista cerrada de Transaction (wiki 8042/8045). R4a
        // (blocklist) da el mensaje más específico cuando el nombre es justamente un evento de
        // disparo de Rule mal escrito como Event (el bug original); R4b (whitelist) cubre cualquier
        // otro nombre de sistema fabricado.
        private static void ValidateEventNames(List<string> activeLines, List<string> violations)
        {
            foreach (var line in activeLines)
            {
                var m = EventHeaderRegex.Match(line);
                if (!m.Success) continue;

                var raw = m.Groups[1].Value.Trim();
                if (raw.Length == 0) continue;

                // Evento propio (custom): nombre entre comillas simples o dobles => siempre válido.
                if (raw.StartsWith("'") || raw.StartsWith("\"")) continue;

                // Evento de control (referencia a un control, ej. Grid1.Load, &boton.Click) => válido.
                if (raw.Contains(".")) continue;

                var normalized = WhitespaceRegex.Replace(raw, string.Empty);

                if (RuleTriggeringEvents.Contains(normalized))
                {
                    violations.Add(
                        $"El evento '{raw}' no es un Event de Transaction: '{raw}' es un evento de " +
                        $"disparo de una Rule. Usa el mecanismo real: una Rule con el sufijo 'on {raw};' " +
                        $"(ejemplo: msg(\"...\") on {raw};), no un bloque Event.");
                    continue;
                }

                if (!TransactionSystemEvents.Contains(normalized))
                {
                    violations.Add(
                        $"El evento '{raw}' no es un evento valido de Transaction. Eventos del sistema " +
                        "validos: Start, After Trn, Exit, TrackContext, OnMessage, Insert, Update, Delete. " +
                        $"Si querias declarar un evento propio, escribe su nombre entre comillas: Event '{raw}'.");
                }
            }
        }

        // Elimina el contenido entre comillas simples (literales de GeneXus) para no marcar
        // 'New'/'For Each' cuando aparecen dentro de un string (ej. Msg('Please choose New')). No
        // maneja comillas escapadas ('' dentro de un literal) de forma perfecta — heurística
        // aceptable, el parser real es la fuente autoritativa.
        private static string StripStringLiterals(string line)
        {
            return Regex.Replace(line, "'[^']*'", "''");
        }
    }
}
