using System;
using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Nexus.Tools.Tools.Registry
{
    /// <summary>
    /// Partes del SDK disponibles en GeneXus.
    /// </summary>
    public static class GxPart
    {
        public const string Source     = "SourcePart";
        public const string Rules      = "RulesPart";
        public const string Events     = "EventsPart";
        public const string Variables  = "VariablesPart";
        public const string WebForm    = "WebFormPart";
        public const string Form       = "FormPart";
        public const string Table      = "TablePart";
        public const string Index      = "IndexPart";
        public const string Sdt           = "SDTPart";
        public const string ServiceSource = "ServiceGroupSourcePart";
        public const string Documentation = "DocumentationPart";
        public const string EXOStructure  = "EXOStructurePart";
        public const string DesignTokens   = "DesignTokensPart";
        public const string DesignStyles   = "DesignStylesPart";
        public const string DesignElements = "DesignElementsPart";
    }

    /// <summary>
    /// Registro central que define qué Parts tiene cada tipo de objeto GeneXus.
    /// Derivado del knowledge base (structure/general.md).
    /// Es la fuente de verdad para validar compatibilidad tool↔objeto.
    /// </summary>
    public static class KbObjectPartRegistry
    {
        private static readonly Dictionary<string, HashSet<string>> _registry =
            new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            // Objetos con SourcePart + RulesPart + VariablesPart
            { "Procedure",    Parts(GxPart.Source, GxPart.Rules, GxPart.Variables) },
            { "DataProvider", Parts(GxPart.Source, GxPart.Rules, GxPart.Variables) },
            { "Report",       Parts(GxPart.Source, GxPart.Rules, GxPart.Variables) },

            // Transaction: TablePart, IndexPart, RulesPart, EventsPart, VariablesPart, WebFormPart
            { "Transaction",  Parts(GxPart.Table, GxPart.Index, GxPart.Rules, GxPart.Events, GxPart.Variables, GxPart.WebForm) },

            // BC (Business Component) = Transaction con IsBusinessComponent=true; mismas partes
            { "BC",           Parts(GxPart.Table, GxPart.Index, GxPart.Rules, GxPart.Events, GxPart.Variables, GxPart.WebForm) },

            // WebPanel: EventsPart, RulesPart, VariablesPart, WebFormPart
            { "WebPanel",     Parts(GxPart.Events, GxPart.Rules, GxPart.Variables, GxPart.WebForm) },

            // WorkPanel (Win32): EventsPart, RulesPart, VariablesPart, FormPart
            { "WorkPanel",    Parts(GxPart.Events, GxPart.Rules, GxPart.Variables, GxPart.Form) },

            // Panel (Mobile): mapea a WorkPanel en SDK Build 18.15.13
            { "Panel",        Parts(GxPart.Events, GxPart.Rules, GxPart.Variables, GxPart.Form) },

            // DataSelector: sin partes de código. Su clase declara solo DataSelectorStructurePart y
            // DocumentationPart (GX16 y GX18); las condiciones van con add_dataselector_condition.
            { "DataSelector", Parts() },

            // Table: TablePart, IndexPart
            { "Table",        Parts(GxPart.Table, GxPart.Index) },

            // DataView: SourcePart
            { "DataView",     Parts(GxPart.Source) },

            // URLRewrite: RulesPart
            { "URLRewrite",   Parts(GxPart.Rules) },

            // SDT: SDTPart
            { "SDT",          Parts(GxPart.Sdt) },

            // MasterPage: SourcePart, RulesPart, EventsPart, VariablesPart, WebFormPart
            { "MasterPage",   Parts(GxPart.Source, GxPart.Rules, GxPart.Events, GxPart.Variables, GxPart.WebForm) },

            // WorkWith: EventsPart, RulesPart, VariablesPart, WebFormPart
            { "WorkWith",     Parts(GxPart.Events, GxPart.Rules, GxPart.Variables, GxPart.WebForm) },

            // Objetos sin Parts de código (solo propiedades)
            { "Query",           Parts() },
            { "Domain",          Parts() },
            // Atributo: objeto de la KB sin parts de código. Registrado para que las tools lo acepten como
            // tipo (list_objects_by_type, check_object_exists, update_object_property, delete_object); se crea
            // con add_transaction_attribute, no con create_object.
            { "Attribute",       Parts() },
            { "Stencil",         Parts() },
            { "DSO",             Parts() },
            { "WebComponent",    Parts() },
            { "UserControl",     Parts() },
            { "File",            Parts() },
            { "Folder",          Parts() },
            { "Module",          Parts() },
            { "Menu",            Parts() },
            { "Dashboard",       Parts() },
            { "Image",           Parts() },
            { "Document",        Parts() },
            { "Theme",           Parts() },
            { "SubTypeGroup",    Parts() },
            { "DeploymentUnit",  Parts() },
            { "BPD",             Parts() },
            { "ExternalObject",  Parts(GxPart.EXOStructure) },

            // Design System Object (DSO) — el moderno, reemplaza al Theme obsoleto
            { "DesignSystem",    Parts(GxPart.DesignTokens, GxPart.DesignStyles, GxPart.DesignElements) },
            { "Language",        Parts() },
            { "Agent",           Parts() },  // GX19+

            // API Object (Service Group): ServiceGroupSourcePart + VariablesPart.
            // EventsPart no está soportado en Build 18.15.13 (U14): obj.Save() lanza excepción de validación.
            { "API",             Parts(GxPart.ServiceSource, GxPart.Variables) },
        };

        /// <summary>Tipos que tienen SourcePart (código ejecutable).</summary>
        public static readonly IReadOnlyList<string> TypesWithSource =
            FilterByPart(GxPart.Source);

        /// <summary>Tipos que tienen EventsPart.</summary>
        public static readonly IReadOnlyList<string> TypesWithEvents =
            FilterByPart(GxPart.Events);

        /// <summary>Tipos que tienen RulesPart.</summary>
        public static readonly IReadOnlyList<string> TypesWithRules =
            FilterByPart(GxPart.Rules);

        /// <summary>Tipos que tienen VariablesPart.</summary>
        public static readonly IReadOnlyList<string> TypesWithVariables =
            FilterByPart(GxPart.Variables);

        /// <summary>Tipos que tienen TablePart (atributos/estructura de tabla).</summary>
        public static readonly IReadOnlyList<string> TypesWithTable =
            FilterByPart(GxPart.Table);

        /// <summary>Todos los tipos registrados.</summary>
        public static IReadOnlyList<string> AllTypes =>
            _registry.Keys.ToList().AsReadOnly();

        /// <summary>Retorna las Parts disponibles para un tipo de objeto.</summary>
        public static IReadOnlyList<string> GetParts(string objectType)
        {
            if (string.IsNullOrWhiteSpace(objectType))
                return new List<string>().AsReadOnly();

            return _registry.TryGetValue(objectType, out var parts)
                ? parts.ToList().AsReadOnly()
                : new List<string>().AsReadOnly();
        }

        // DocumentationPart (pestaña Documentation) verificada contra el SDK real (C:\GeneXus\18\
        // Artech.Genexus.Common.dll): estos tipos la declaran en su [KBObjectComposition]. Es una
        // Part transversal de texto libre, NO de código — por eso vive aparte de _registry:
        // así GetParts() (y los consumidores que recorren las Parts de código) no cambian.
        private static readonly HashSet<string> _documentationTypes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Procedure", "DataProvider", "Report", "Transaction", "BC", "WebPanel",
            "WorkPanel", "Panel", "DataSelector", "DataView", "URLRewrite", "SDT", "API"
        };

        /// <summary>Indica si un tipo de objeto tiene una Part específica.</summary>
        public static bool HasPart(string objectType, string part)
        {
            if (string.IsNullOrEmpty(objectType) || string.IsNullOrEmpty(part))
                return false;
            if (string.Equals(part, GxPart.Documentation, StringComparison.OrdinalIgnoreCase))
                return _documentationTypes.Contains(objectType);
            if (!_registry.TryGetValue(objectType, out var parts))
                return false;
            return parts.Contains(part);
        }

        /// <summary>Indica si el tipo de objeto está registrado.</summary>
        public static bool IsKnownType(string objectType)
        {
            return !string.IsNullOrEmpty(objectType) && _registry.ContainsKey(objectType);
        }

        /// <summary>Valida que un Part es válido para un tipo; retorna mensaje de error o null.</summary>
        public static string ValidatePartForType(string objectType, string part)
        {
            if (!IsKnownType(objectType))
                return $"Tipo de objeto desconocido: '{objectType}'.";

            if (!HasPart(objectType, part))
            {
                var available = GetParts(objectType);
                string avail = available.Count > 0
                    ? string.Join(", ", available)
                    : "(sin Parts de código)";
                return $"El objeto '{objectType}' no tiene '{part}'. Parts disponibles: {avail}.";
            }

            return null;
        }

        private static HashSet<string> Parts(params string[] parts) =>
            new HashSet<string>(parts, StringComparer.OrdinalIgnoreCase);

        private static IReadOnlyList<string> FilterByPart(string part) =>
            _registry
                .Where(kv => kv.Value.Contains(part))
                .Select(kv => kv.Key)
                .ToList()
                .AsReadOnly();
    }
}
