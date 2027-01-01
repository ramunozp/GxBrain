using System;
using System.Collections.Generic;
using System.IO;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Conocimiento (skills/RAG) según la versión de GeneXus del build. En el build GX16 (constante GX16) no se
    /// entregan los documentos de objetos que no existen en GeneXus 16, y se agrega un aviso universal para que
    /// el LLM (chat o Claude por MCP) no proponga esas funciones.
    /// </summary>
    public static class GxVersionKnowledge
    {
#if GX16
        public const bool IsGx16 = true;
#else
        public const bool IsGx16 = false;
#endif

        /// <summary>Documentos solo de GeneXus 17/18: Design System (DSO), objetos API y URL Rewrite.</summary>
        private static readonly HashSet<string> Gx18OnlyFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "genexus-dso-rag.md", "genexus-dso.md",
            "genexus-apiobject-rag.md", "genexus-apiobject.md",
            "genexus-rewriter-rag.md", "genexus-rewriter.md",
            "genexus-urlrewrite-rag.md", "genexus-urlrewrite.md",
        };

        /// <summary>Aviso que se suma a los skills universales en el build GX16.</summary>
        public const string Gx16Notice =
            "## GeneXus 16\n" +
            "Esta KB es de GeneXus 16. No existen: Design System (objetos DSO, tokens, styles, elements), objetos API " +
            "(usa Procedures expuestos como REST) ni objetos URL Rewrite. No los propongas ni los crees: las tools de " +
            "GxBrain para esos objetos (y create_masterpage, apply_design e import_template, que dependen del Design System) " +
            "responden que no existen en GeneXus 16. WorkWithPlus sí existe; en sus instancias " +
            "algunos datos de versión y fechas de generación vienen vacíos.\n";

        /// <summary>true si el documento no debe entregarse en la versión indicada.</summary>
        public static bool IsExcluded(string fileName, bool gx16)
        {
            if (!gx16 || string.IsNullOrWhiteSpace(fileName)) return false;
            return Gx18OnlyFiles.Contains(Path.GetFileName(fileName));
        }

        /// <summary>Igual que <see cref="IsExcluded(string,bool)"/> con la versión de este build.</summary>
        public static bool IsExcluded(string fileName) => IsExcluded(fileName, IsGx16);
    }
}
