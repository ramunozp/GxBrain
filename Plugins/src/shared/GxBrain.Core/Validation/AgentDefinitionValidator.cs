using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GxBrain.Core.Models;

namespace GxBrain.Core.Validation
{
    // Validador estático de definiciones de agente. Corre al cargar cada .md en AgentLoader.
    // Un agente marcado como inválido NO se ejecuta, pero se muestra en /agent list como INVALID
    // con el motivo. Las reglas son heurísticas puras (sin acceso a la KB real) — no reemplazan
    // la validación de código en runtime (AgentCodeDomainValidator + validate_part_syntax).
    public static class AgentDefinitionValidator
    {
        // Devuelve lista de violaciones. Si está vacía, el agente es válido.
        public static List<string> Validate(AgentDefinition agent, IReadOnlyList<AgentDefinition> allAgents)
        {
            var violations = new List<string>();
            if (agent == null) { violations.Add("Definición nula."); return violations; }

            CheckWriteWithoutConcreteInstructions(agent, violations);
            CheckCircularOrMissingDependsOn(agent, allAgents, violations);
            CheckTriggerToolsCompatibility(agent, violations);

            return violations;
        }

        // R1: tools: [write] pero las instrucciones no mencionan ninguna acción concreta de escritura.
        // Heurística: buscar verbos de acción (agregar, crear, insertar, modificar, proponer, inyectar,
        // escribir, cambiar, eliminar) en las instrucciones.
        private static void CheckWriteWithoutConcreteInstructions(AgentDefinition agent, List<string> violations)
        {
            if (!agent.CanWrite) return;

            var instructions = agent.Instructions ?? "";
            var writeVerbs = new[] {
                "agreg", "añad", "crea", "insert", "modific", "propon", "inyect", "escrib",
                "cambi", "elimin", "borr", "gener", "add ", "create", "insert", "update",
                "write", "delete", "remove", "set_part", "add_var", "add_trans", "add_event",
                "add_rule", "suggest", "noaccept", "default("
            };

            var hasWriteVerb = writeVerbs.Any(v =>
                instructions.IndexOf(v, StringComparison.OrdinalIgnoreCase) >= 0);

            if (!hasWriteVerb)
                violations.Add("R1: declara tools: [write] pero las instrucciones no contienen verbos de escritura concretos. " +
                    "Si solo informa, usa tools: [read].");
        }

        // R4: depends_on con referencias circulares o a agentes que no existen.
        private static void CheckCircularOrMissingDependsOn(AgentDefinition agent,
            IReadOnlyList<AgentDefinition> allAgents, List<string> violations)
        {
            if (agent.DependsOn == null || agent.DependsOn.Count == 0) return;
            if (allAgents == null || allAgents.Count == 0)
            {
                // Sin contexto de otros agentes, no podemos validar — se asume correcto
                return;
            }

            var allNames = new HashSet<string>(
                allAgents.Select(a => a.Name),
                StringComparer.OrdinalIgnoreCase);

            foreach (var dep in agent.DependsOn)
            {
                if (string.IsNullOrWhiteSpace(dep)) continue;

                if (!allNames.Contains(dep))
                    violations.Add($"R4: depends_on '{dep}' no coincide con ningún agente registrado. " +
                        "Verifica que el nombre sea exacto y que el agente exista.");

                if (string.Equals(dep, agent.Name, StringComparison.OrdinalIgnoreCase))
                    violations.Add($"R4: depends_on '{dep}' se referencia a sí mismo — dependencia circular.");
            }

            // Detección de ciclos simples (A → B → A)
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (HasCycle(agent.Name, allAgents, visited))
                violations.Add("R4: ciclo detectado en depends_on. Revisá las dependencias entre agentes.");
        }

        private static bool HasCycle(string currentName, IReadOnlyList<AgentDefinition> allAgents,
            HashSet<string> visited, int depth = 0)
        {
            if (depth > 10) return true; // profundidad excesiva = ciclo probable
            if (!visited.Add(currentName)) return true; // ya visitado = ciclo

            var current = allAgents.FirstOrDefault(a =>
                string.Equals(a.Name, currentName, StringComparison.OrdinalIgnoreCase));
            if (current?.DependsOn == null) return false;

            foreach (var dep in current.DependsOn)
            {
                if (HasCycle(dep, allAgents, visited, depth + 1))
                    return true;
            }

            visited.Remove(currentName);
            return false;
        }

        // R5: Trigger/objectTypes/tools incompatible.
        private static void CheckTriggerToolsCompatibility(AgentDefinition agent, List<string> violations)
        {
            // on_modify necesita al menos read para ver qué cambió
            if (agent.Trigger == AgentTrigger.OnModify && !agent.CanRead && !agent.CanWrite)
                violations.Add("R5: trigger on_modify requiere al menos tools: [read] para comparar el estado anterior.");

            // on_create con objectTypes vacío = se dispara sobre CUALQUIER objeto nuevo — casi nunca es deseado
            if (agent.Trigger == AgentTrigger.OnCreate && (agent.ObjectTypes == null || agent.ObjectTypes.Count == 0))
                violations.Add("R5: trigger on_create con objectTypes vacío se dispara sobre TODOS los tipos. " +
                    "Especifica los tipos relevantes (ej. [Transaction]) para evitar falsos positivos.");

            // on_open con objectTypes vacío y sin read = no puede hacer nada útil
            if (agent.Trigger == AgentTrigger.OnOpen && !agent.CanRead && !agent.CanWrite)
                violations.Add("R5: trigger on_open sin tools de lectura ni escritura — el agente no puede hacer nada.");
        }
    }
}
