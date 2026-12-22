namespace GxBrain.Cortex.Context
{
    /// <summary>Partes que componen el contexto que se manda al LLM por prompt.</summary>
    public class ContextAssemblyInput
    {
        public string SystemPrompt { get; set; }       // la "ley" (SystemPromptBuilder)
        public string KbManifestSummary { get; set; }  // mapa global resumido
        public string UniversalRag { get; set; }      // RAG universal (variables, best practices)
        public string UniversalSkill { get; set; }     // skill universal (variables, best practices)
        public string Rag { get; set; }                // secciones RAG (tipo detectado + pedidas)
        public string TypeSkill { get; set; }           // skill (guía) del tipo de objeto detectado
        // RAG de tipos DECLARADOS por la fase activa (PhaseDefinition.ObjectTypes) que no sea el tipo
        // detectado — cubre objetos que la fase va a crear y todavía no están en el inventario de la KB,
        // así que no se pueden detectar por texto/inventario como el objeto en foco.
        public string PhaseObjectsRag { get; set; }
        public string MentionedRag { get; set; }       // RAG traído por MENCIÓN (keywords del prompt)
        public string MentionedSkill { get; set; }     // skills traídos por MENCIÓN (keywords del catálogo)
        public string SdtDefinitions { get; set; }      // estructura real de SDT mencionados (leída de la KB)
        public string ObjectContent { get; set; }      // parts del objeto en foco
        public string PatternContext { get; set; }     // patrón del objeto en foco (generado / padre con instancia)
        public string History { get; set; }            // historial reciente
        public string LearnedErrors { get; set; }      // errores reales de GeneXus ya vistos por Sentinel (por máquina)
    }
}
