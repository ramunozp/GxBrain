using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    // Cuándo se dispara un agente. Semántica exacta de cada valor: ver CURRENT_TASK_SPEC.md §2.1.
    public enum AgentTrigger
    {
        Unknown,   // valor de front-matter desconocido → el agente se ignora, no rompe el arranque
        OnOpen,    // transición cerrado→abierto de un objeto (AfterOpenDocument, una vez por apertura real)
        OnCreate,  // create_object aplicado con éxito vía GxBrain
        OnModify,  // objeto existente modificado y grabado (vía plan de GxBrain o edición manual + save)
        OnManual   // disparo manual vía /agent run <nombre> [scope] — ejecuta sobre objetos de la KB
    }

    // Definición de un agente autónomo de KB, parseada desde un archivo Markdown con front-matter
    // (ver AgentLoader). Vive en dos niveles: Plugins/knowledge/agents/ (todas las KB) y
    // {gxBrainDir}/agents/ (una KB puntual) — ambos se suman, nunca se reemplazan entre sí.
    public class AgentDefinition
    {
        public string Name { get; set; }
        public AgentTrigger Trigger { get; set; }

        // Vacío o null = aplica a cualquier tipo de objeto GeneXus.
        public List<string> ObjectTypes { get; set; } = new List<string>();

        public bool CanRead { get; set; }
        public bool CanWrite { get; set; }

        // Nombres concretos de tools gxbrain_* que el agente necesita (ej: "gxbrain_get_transaction_attributes").
        // Vacío = modo legacy (se usan CanRead/CanWrite derivados de "read"/"write" en el YAML).
        // No vacío = el agente fue generado/validado y declara exactamente qué tools usa.
        public List<string> DeclaredTools { get; set; } = new List<string>();

        // true si el archivo .md empieza con el marcador "# @gxbrain" (agente generado o validado).
        // La validación/reescritura solo se dispara para agentes SIN este marcador.
        public bool HasGxBrainMarker { get; set; }

        // Nombres de agentes que DEBEN ejecutarse antes que este sobre el mismo objeto+trigger.
        // El scheduler de agentes respeta este orden: si un agente A depende de B, B corre primero.
        // Si B no existe o está deshabilitado, A se ejecuta igual sin bloquearse.
        public List<string> DependsOn { get; set; } = new List<string>();

        // true (default): el código/reglas del agente se inserta comentado (inactivo).
        // false: el código se inserta ACTIVO, aplicándose directo en la KB sin comentar.
        // Las reglas de alcance (ChangesExistingLines) y ValidateAndCorrect siguen corriendo.
        public bool Commented { get; set; } = true;

        // Instrucciones en texto libre (cuerpo del .md, después del front-matter).
        public string Instructions { get; set; }

        // Ruta del .md de origen — solo para logging/diagnóstico, no afecta el comportamiento.
        public string SourcePath { get; set; }

        // Validación en tiempo de carga (AgentDefinitionValidator). Si no es válido, el agente
        // NO se ejecuta y se muestra como INVALID en /agent list con el motivo.
        public bool IsValid { get; set; } = true;
        public string InvalidReason { get; set; }

        public bool AppliesToType(string objectType)
        {
            if (ObjectTypes == null || ObjectTypes.Count == 0) return true;
            if (string.IsNullOrWhiteSpace(objectType)) return false;
            foreach (var t in ObjectTypes)
                if (string.Equals(t, objectType, System.StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
    }
}
