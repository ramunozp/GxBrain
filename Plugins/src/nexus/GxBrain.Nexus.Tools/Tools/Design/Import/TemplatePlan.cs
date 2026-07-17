using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Design.Import
{
    /// <summary>
    /// Plan de diseño extraído de una plantilla web real (no inventado): tokens + estructura +
    /// componentes. Lo produce TemplateAnalyzer desde el HTML/CSS; lo consume ImportTemplateTool
    /// para alimentar create_design/create_masterpage/create_home. Es transparente (se devuelve
    /// en el resultado) para que el caller/LLM pueda revisar/ajustar el mapeo semántico.
    /// </summary>
    public class TemplatePlan
    {
        public string SourceUrl { get; set; }
        /// <summary>Tokens de diseño (paleta/fuente/radius) derivados del CSS real.</summary>
        public DesignTokenSet Tokens { get; set; } = new DesignTokenSet();
        /// <summary>"sidebar" (rail lateral, ej. TailAdmin) o "topnav" (barra arriba).</summary>
        public string Layout { get; set; } = "sidebar";
        /// <summary>Marca/título detectado (title, logo alt, h1).</summary>
        public string Brand { get; set; } = "GxBrain";
        /// <summary>Cards de métrica detectadas: "Etiqueta:Valor[:Delta][:IconoFA]".</summary>
        public List<string> Cards { get; set; } = new List<string>();
        /// <summary>Filas de tabla detectadas: "col1|col2|col3|col4".</summary>
        public List<string> TableRows { get; set; } = new List<string>();
        /// <summary>Menú jerárquico del template (top-level + submenús).</summary>
        public List<MenuNode> Menu { get; set; } = new List<MenuNode>();
        /// <summary>Diagnóstico: candidatos de color rankeados, conteos, decisiones.</summary>
        public List<string> Notes { get; set; } = new List<string>();
    }
}
