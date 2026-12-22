using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    /// <summary>
    /// Convierte los settings de nombres de objetos de un patrón (sección Objects del XML de PatternSettings)
    /// en plantillas de nombre reales. Sin tipos del SDK: se prueba sin el IDE.
    ///
    /// Fuente: C:\GeneXus\18\Packages\Patterns\WorkWithPlus\WorkWithPlusSettings.xml, ElementType "Objects":
    /// atributos View, ExtraView, Selection, ExtraSelection, AssociationSelection, Association, Prompt,
    /// PromptMultiple, Export, ExportReport, ExportCSV, ImportExcel, ImportCSV, DataSelector,
    /// TitleFilterServiceProc, LoadDVCombo, CalculateGroupTotalizers, LoadDynamicSectionData; cada valor usa el
    /// marcador &lt;Object&gt; (p.ej. Selection DefaultValue="WW&lt;Object&gt;", DataSelector DefaultValue="&lt;Object&gt;DS").
    /// El atributo ausente en el XML equivale al DefaultValue del esquema (tabla Defaults).
    /// </summary>
    public static class PatternSettingsNaming
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(PatternSettingsNaming));
        public const string ObjectMarker = "<Object>";

        // Atributo de Objects (esquema) -> PatternObject.Id de la definición WorkWithPlus (def.json verificado en vivo).
        // Descripciones del esquema: Selection="selection (work with) objects", DataSelector="Data Selectors of
        // selection objects", TitleFilterServiceProc="dynamic title filtering of selection objects", etc.
        private static readonly Dictionary<string, string> AttributeToRole =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "View", "View" }, { "Selection", "Selection" },
                { "Export", "ExportSelection" }, { "ExportReport", "ExportReportSelection" },
                { "ExportCSV", "ExportCSVSelection" }, { "ImportExcel", "ImportExcelSelection" },
                { "ImportCSV", "ImportCSVSelection" }, { "DataSelector", "GridDataSelector" },
                { "TitleFilterServiceProc", "GridTitleFilterProc" }, { "LoadDVCombo", "LoadDVCombo" },
                { "CalculateGroupTotalizers", "CalculateGroupTotalizersSelection" },
                { "LoadDynamicSectionData", "LoadDynamicSectionData" },
            };

        // DefaultValue de cada atributo en el esquema.
        private static readonly Dictionary<string, string> Defaults =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "View", "View<Object>" }, { "ExtraView", "View<Object>" }, { "Selection", "WW<Object>" },
                { "ExtraSelection", "ExtraWW<Object>" }, { "AssociationSelection", "AssociationWW<Object>" },
                { "Association", "Association<Object>" }, { "Prompt", "Prompt<Object>" },
                { "PromptMultiple", "PromptM<Object>" }, { "Export", "Export<Object>" },
                { "ExportReport", "ExportReport<Object>" }, { "ExportCSV", "ExportCSV<Object>" },
                { "ImportExcel", "<Object>ImportExcel" }, { "ImportCSV", "<Object>ImportCSV" },
                { "DataSelector", "<Object>DS" }, { "TitleFilterServiceProc", "Get<Object>FilterData" },
                { "LoadDVCombo", "LoadDVCombo<Object>" }, { "CalculateGroupTotalizers", "CalculateGrpTot<Object>" },
                { "LoadDynamicSectionData", "<Object>_LoadDynamicSectionData" },
            };

        /// <summary>Plantillas reales ("{Parent.Name}" ya sustituido por el marcador) a partir del XML de settings.
        /// defTemplates aporta el tipo esperado por rol. Devuelve lista vacía (con log) si no hay sección Objects.</summary>
        public static List<PatternObjectTemplate> FromSettingsXml(string settingsXml,
            IEnumerable<PatternObjectTemplate> defTemplates)
        {
            var result = new List<PatternObjectTemplate>();
            if (string.IsNullOrWhiteSpace(settingsXml)) return result;
            try
            {
                var doc = XDocument.Parse(settingsXml);
                var objects = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Objects");
                if (objects == null)
                {
                    Log.Warn("[Patterns][Rol] Los settings no tienen sección 'Objects'; se usará la definición.");
                    return result;
                }
                var types = (defTemplates ?? Enumerable.Empty<PatternObjectTemplate>())
                    .Where(t => t != null && t.Id != null)
                    .GroupBy(t => t.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First().TypeName, StringComparer.Ordinal);

                foreach (var attr in Defaults.Keys)
                {
                    var xa = objects.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, attr, StringComparison.OrdinalIgnoreCase));
                    bool fromXml = xa != null && !string.IsNullOrEmpty(xa.Value);
                    string value = fromXml ? xa.Value : Defaults[attr];
                    string role = AttributeToRole.TryGetValue(attr, out var r) ? r : attr;
                    types.TryGetValue(role, out var type);
                    result.Add(new PatternObjectTemplate
                    {
                        Id = role,
                        TypeName = type,
                        NameTemplate = value.Replace(ObjectMarker, "{Parent.Name}"),
                        SettingsAttribute = attr,
                        FromSettingsXml = fromXml
                    });
                }
            }
            catch (Exception ex)
            {
                Log.Error("[Patterns][Rol] No se pudo interpretar el XML de settings.", ex);
            }
            return result;
        }
    }
}
