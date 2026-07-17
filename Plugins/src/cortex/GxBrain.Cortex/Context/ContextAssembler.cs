using System.Text;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Arma el contexto final por prompt juntando las partes NO vacías, cada una con su encabezado.
    /// Lógica pura — el slice "según el chat".
    /// </summary>
    public static class ContextAssembler
    {
        public static string Assemble(ContextAssemblyInput input)
        {
            var sb = new StringBuilder();
            Append(sb, null,                            input?.SystemPrompt);
            Append(sb, "## Mapa de la KB",              input?.KbManifestSummary);
            Append(sb, "## Referencia Universal (RAG)", input?.UniversalRag);
            Append(sb, "## Guía Universal (Skills)",   input?.UniversalSkill);
            Append(sb, "## Referencia (RAG tipo)",     input?.Rag);
            Append(sb, "## Guía del tipo (Skill)",     input?.TypeSkill);
            Append(sb, "## Referencia (RAG objetos de la fase)", input?.PhaseObjectsRag);
            Append(sb, "## Referencia (RAG mencionado)", input?.MentionedRag);
            Append(sb, "## Definiciones reales de SDT (KB)", input?.SdtDefinitions);
            Append(sb, "## Reglas aprendidas de errores reales", input?.LearnedErrors);
            Append(sb, "## Contenido del objeto",      input?.ObjectContent);
            Append(sb, "## Historial",                 input?.History);
            return sb.ToString().TrimEnd();
        }

        private static void Append(StringBuilder sb, string header, string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return;
            if (header != null) sb.AppendLine(header);
            sb.AppendLine(body.Trim());
            sb.AppendLine();
        }
    }
}
