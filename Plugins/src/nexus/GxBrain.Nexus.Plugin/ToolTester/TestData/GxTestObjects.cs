using System.Collections.Generic;

namespace GxBrain.Nexus.Plugin.ToolTester.TestData
{
    public class GxTestObjectDefinition
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string Description { get; set; }
        public string Module { get; set; }
        public List<string> Tags { get; set; } = new List<string>();
    }

    public static class GxTestObjects
    {
        public const string FolderName = "GxBrain_Test";
        public const string Prefix = "GxTest_";
        // Data Store de prueba (environment-level, no es un KBObject de la lista All/Complex).
        public const string DataStoreName = Prefix + "DataStore";

        // Tipos soportados por create_object en GeneXus Build 18.15.13.
        // Removidos por no tener API de creación directa en este SDK:
        //   MasterPage, Query, Dashboard, Document, WorkWith, Table
        public static readonly List<GxTestObjectDefinition> All = new List<GxTestObjectDefinition>
        {
            // PRIMERO: carpeta contenedora — debe existir antes que cualquier move_object_to_folder
            new GxTestObjectDefinition
            {
                Name = FolderName,
                Type = "Folder",
                Description = "Carpeta contenedora de pruebas GxToolTester",
                Module = null,
                Tags = new List<string> { "folder" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "Transaction",
                Type = "Transaction",
                Description = "Transaccion de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "table", "attributes", "levels" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "Procedure",
                Type = "Procedure",
                Description = "Procedimiento de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "source", "rules", "variables" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "WebPanel",
                Type = "WebPanel",
                Description = "WebPanel de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "events", "variables", "webform" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "DataProvider",
                Type = "DataProvider",
                Description = "DataProvider de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "source", "rules", "variables" }
            },
            // BC no es un tipo independiente: se habilita la propiedad BC en una Transaction existente.
            // Se prueba en MODIFY sobre GxTest_Transaction.
            new GxTestObjectDefinition
            {
                Name = Prefix + "SDT",
                Type = "SDT",
                Description = "SDT de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "sdt", "structure", "items" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "Domain",
                Type = "Domain",
                Description = "Domain de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "domain", "enumvalues" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "DataSelector",
                Type = "DataSelector",
                Description = "DataSelector de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "rules", "variables" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "DataView",
                Type = "DataView",
                Description = "DataView de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "source" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "URLRewrite",
                Type = "URLRewrite",
                Description = "URLRewrite de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "rules" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "Folder",
                Type = "Folder",
                Description = "Carpeta de prueba GxToolTester",
                Module = null,
                Tags = new List<string> { "folder" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "Module",
                Type = "Module",
                Description = "Modulo de prueba GxToolTester",
                Module = null,
                Tags = new List<string> { "module" }
            },
            // Image requiere un archivo de imagen asignado: no incluida en tests automáticos.
            new GxTestObjectDefinition
            {
                Name = Prefix + "Theme",
                Type = "Theme",
                Description = "Theme de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "theme" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "Menu",
                Type = "Menu",
                Description = "Menu de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "menu" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "ExternalObject",
                Type = "ExternalObject",
                Description = "ExternalObject de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "external" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "UserControl",
                Type = "UserControl",
                Description = "UserControl de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "usercontrol" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "ApiObject",
                Type = "API",
                Description = "API Object de prueba GxToolTester",
                Module = FolderName,
                Tags = new List<string> { "api", "source", "variables" }
            },
            new GxTestObjectDefinition
            {
                Name = Prefix + "Image",
                Type = "Image",
                Description = "Image de prueba GxToolTester (bitmap generado)",
                Module = FolderName,
                Tags = new List<string> { "image" }
            }
        };

        // ── Objetos para escenarios COMPLEX ──────────────────────────────────
        // Creados y eliminados exclusivamente por PhaseComplex.
        // Requieren que los objetos de All ya existan (Transaction, DataSelector, SDT, Domain).
        public static readonly List<GxTestObjectDefinition> Complex = new List<GxTestObjectDefinition>
        {
            new GxTestObjectDefinition
            {
                Name        = Prefix + "PrcComplex",
                Type        = "Procedure",
                Description = "Procedure complejo: vars primitivas + SDT + Domain + Attribute, ForEach, DataSelector, DataProvider",
                Module      = FolderName,
                Tags        = new List<string> { "complex", "source", "variables", "rules", "foreach", "dataselector" }
            },
            new GxTestObjectDefinition
            {
                Name        = Prefix + "WbpComplex",
                Type        = "WebPanel",
                Description = "WebPanel complejo: vars primitivas + SDT Messages, events Start/Load/User, rules",
                Module      = FolderName,
                Tags        = new List<string> { "complex", "events", "variables", "rules", "sdt" }
            },
            new GxTestObjectDefinition
            {
                Name        = Prefix + "TrnComplex",
                Type        = "Transaction",
                Description = "Transaction compleja: atributos multi-tipo, SDT vars, BC, rules error/msg/default, events",
                Module      = FolderName,
                Tags        = new List<string> { "complex", "table", "variables", "rules", "events", "bc" }
            },
            new GxTestObjectDefinition
            {
                Name        = Prefix + "DpComplex",
                Type        = "DataProvider",
                Description = "DataProvider complejo: Output a SDT + navegación de Transaction",
                Module      = FolderName,
                Tags        = new List<string> { "complex", "source", "variables", "rules" }
            },
            new GxTestObjectDefinition
            {
                Name        = Prefix + "ApiComplex",
                Type        = "API",
                Description = "API complejo: Service Source mapea un servicio al Procedure implementador",
                Module      = FolderName,
                Tags        = new List<string> { "complex", "api", "source", "variables" }
            },
        };

        public static GxTestObjectDefinition GetByType(string type)
        {
            return All.Find(o => o.Type == type);
        }

        public static GxTestObjectDefinition GetByName(string name)
        {
            return All.Find(o => o.Name == name);
        }

        public static List<GxTestObjectDefinition> GetByTag(string tag)
        {
            return All.FindAll(o => o.Tags.Contains(tag));
        }
    }
}