using System.IO;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>Rutas puras del importador (testeables sin KB).</summary>
    public static class DesignPaths
    {
        public static string DesignsDir(string envDir) => Path.Combine(envDir, "web", "GxBrain", "designs");
        public static string DocsDir(string envDir)    => Path.Combine(envDir, "web", "GxBrain", "docs");
        public static string ManifestFile(string envDir, string name) => Path.Combine(DesignsDir(envDir), name + ".json");
        public static string DocFile(string envDir, string name)      => Path.Combine(DocsDir(envDir), "dso_" + name + ".md");

        // Reportes de generate_kb_documentation: {environment}/web/GxBrain/docs/{nombre}.md
        // Reusa la carpeta docs existente (misma que DocFile de DSO).
        public static string KbDocumentationDir(string envDir) => DocsDir(envDir);
        public static string KbDocumentationFile(string envDir, string reportName) =>
            Path.Combine(KbDocumentationDir(envDir), reportName + ".md");

        // Cada corrida de generate_kb_documentation vive en su propia carpeta
        // (docs/Reporte-{fecha_hora}/) — funcional.html, tecnico.html y SVG/ quedan juntos y
        // separados de corridas anteriores (decisión explícita del usuario 2026-07-16).
        public static string KbDocumentationRunDir(string envDir, string runFolder) =>
            Path.Combine(KbDocumentationDir(envDir), runFolder);
    }
}
