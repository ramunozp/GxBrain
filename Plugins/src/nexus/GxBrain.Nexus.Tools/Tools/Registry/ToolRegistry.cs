using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Nexus.Tools.Tools.Crud;
using GxBrain.Nexus.Tools.Tools.Design;
using GxBrain.Nexus.Tools.Tools.Documentation;
using GxBrain.Nexus.Tools.Tools.Exo;
using GxBrain.Nexus.Tools.Tools.History;
using GxBrain.Nexus.Tools.Tools.Ide;
using GxBrain.Nexus.Tools.Tools.LoginTools;
using GxBrain.Nexus.Tools.Tools.Memory;
using GxBrain.Nexus.Tools.Tools.Navigation;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxBrain.Nexus.Tools.Tools.Patterns;
using GxBrain.Nexus.Tools.Tools.RecycleBin;
using GxBrain.Nexus.Tools.Tools.Sdt;
using GxBrain.Nexus.Tools.Tools.SubtypeGroup;
using GxBrain.Nexus.Tools.Tools.Transaction;
using GxBrain.Nexus.Tools.Tools.UiTools;
using GxBrain.Nexus.Tools.Tools.Xpz;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Registry
{
    /// <summary>
    /// Registro central de todas las tools disponibles para MCP/LLM.
    /// El McpBridge usa este registro para exponer y despachar tools.
    /// </summary>
    public class ToolRegistry
    {
        private static readonly GxLogger Log = GxLogger.For<ToolRegistry>();

        private readonly Dictionary<string, IKbTool> _tools;
        // Tools internas (ocultas al LLM): invocables con Get/Invoke pero ausentes de GetAll/GetForObjectType/GetForPart.
        private readonly Dictionary<string, IKbTool> _internalTools =
            new Dictionary<string, IKbTool>(StringComparer.OrdinalIgnoreCase);
        private readonly IRecycleBinRepository _recycleBin;
        private readonly IMemoryService _memory;
        private readonly ILoginService _login;

        public ToolRegistry(IRecycleBinRepository recycleBin = null, IMemoryService memory = null, ILoginService login = null)
        {
            _recycleBin = recycleBin;
            _memory     = memory;
            _login      = login;
            _tools = new Dictionary<string, IKbTool>(StringComparer.OrdinalIgnoreCase);
            Log.Info("[ToolRegistry] Iniciando RegisterAll()...");
            RegisterAll();
            Log.Info($"[ToolRegistry] RegisterAll() completado. Total tools registradas: {_tools.Count}.");
            Log.Info($"ToolRegistry inicializado con {_tools.Count} tools.");
        }

        private void RegisterAll()
        {
            // IDE
            Register(new ListOpenObjectsTool());
            Register(new CloseDeletedEditorsTool());
            Register(new GetKbInfoTool());
            Register(new GetActiveEnvironmentTool());

            // Patrones (instancias y objetos generados; solo lectura)
            Register(new ListPatternInstancesTool());
            Register(new GetPatternInstanceTool());
            Register(new GetGeneratedObjectsForInstanceTool());
            Register(new GetInstanceForGeneratedObjectTool());
            Register(new GetPatternDefinitionTool());
            Register(new GetWwpSettingsTool());
            Register(new FindWwpUsageTool());

            // Navegación
            Register(new CheckObjectExistsTool());
            Register(new GetObjectTypeTool());
            Register(new GetObjectContextTool());
            Register(new GetAvailablePartsTool());
            Register(new SearchKbObjectsTool());
            Register(new ListObjectsByTypeTool());
            Register(new GetObjectPropertiesTool());
            Register(new FindAttributeUsageTool());
            Register(new OpenKbObjectsTool());

            // Lectura de Parts
            Register(new GetPartContentTool());
            Register(new GetSourcePartTool());
            Register(new GetRulesPartTool());
            Register(new GetEventsPartTool());
            Register(new GetVariablesPartTool());
            Register(new ValidatePartSyntaxTool());

            // Escritura de Parts
            Register(new SetPartContentTool());
            Register(new SuggestCodeHunksTool());
            Register(new AddVariableTool());
            Register(new AddSdtVariableTool());
            Register(new UpdateVariableTool());
            Register(new RemoveVariableTool());
            Register(new AddEventTool());
            Register(new AddRuleTool());
            Register(new UpdateObjectPropertyTool());

            // CRUD de objetos
            Register(new CreateObjectTool());
            Register(new CreateDataStoreTool());
            Register(new DeleteObjectTool(_recycleBin));
            Register(new RenameObjectTool());
            Register(new MoveObjectToFolderTool());

            // Transaction
            Register(new GetTransactionAttributesTool());
            Register(new AddTransactionAttributeTool());
            Register(new RemoveTransactionAttributeTool());
            Register(new GetTransactionLevelsTool());
            Register(new AddTransactionLevelTool());
            Register(new TableManageIndexTool());

            // SubType Group (grupo de subtipos)
            Register(new GetSubtypeGroupTool());
            Register(new CreateSubtypeGroupTool());
            Register(new AddSubtypeTool());

            // ExternalObject
            Register(new AddExternalMethodTool());

            // UI / objetos varios (DataSelector, Menu, Theme)
            Register(new AddDataSelectorConditionTool());
            Register(new AddMenuOptionTool());
            Register(new AddThemeStyleTool());
            Register(new AddThemeColorTool());
            Register(new AddUrlRewriteRuleTool());
            Register(new SetUserControlSourceTool());
            Register(new SetWebFormContentTool());

            // Importador de diseño (DSO generator)
            Register(new CreateDesignTool());
            Register(new ListDesignsTool());
            Register(new DescribeDesignTool());
            Register(new GetDesignClassTool());

            // Catálogo global de controles GeneXus (vocabulario para armar pantallas)
            Register(new ListControlsTool());
            Register(new DescribeControlTool());

            // Design System Objects (DSO moderno)
            Register(new ListDsosTool());
            Register(new DumpDsoTool());
            Register(new CreateMasterPageTool());
            Register(new ApplyDesignTool());
            Register(new CreateHomeTool());
            Register(new GxBrain.Nexus.Tools.Tools.Design.Import.ImportTemplateTool());
            Register(new GxBrain.Nexus.Tools.Tools.Design.Import.CleanupDesignTool(_recycleBin));

            // SDT / Domain
            Register(new GetSdtStructureTool());
            Register(new GetSdtItemsTool());
            Register(new AddSdtItemTool());
            Register(new AddSdtLevelTool());
            Register(new GetDomainValuesTool());

            // XPZ
            Register(new ReadXpzTool());
            Register(new ExportObjectsXpzTool());
            Register(new ExportRefsXpzTool());
            Register(new ImportXpzTool());
            Register(new OpenXpzObjectsTool());

            // Papelera de reciclaje (solo si el repositorio está disponible)
            if (_recycleBin != null)
            {
                Register(new ListRecycleBinTool(_recycleBin));
                Register(new RestoreObjectTool(_recycleBin));
                Register(new EmptyRecycleBinTool(_recycleBin));
            }

            // Historial de sesión (solo si el servicio de memoria está disponible)
            if (_memory != null)
            {
                Register(new SearchHistoryTool(_memory));
                Register(new GetRecentHistoryTool(_memory));
                Register(new GetUsageStatsTool(_memory));
            }

            // Historial de objetos GeneXus — diagnóstico experimental
            Register(new GetObjectHistoryTool());
            Register(new GetObjectVersionTool());

            // Documentación (reporte doble-vista funcional + técnica)
            Register(new GenerateKbDocumentationTool());
            Register(new SaveKbDocumentationTool());
            Register(new GetFormLayoutTool());

            // Login con GitHub (solo si hay servicio de login): únicas tools permitidas sin sesión.
            if (_login != null)
            {
                Register(new GxBrainLoginTool(_login));
                Register(new GxBrainLoginStatusTool(_login));
                Register(new GxBrainWhoAmITool(_login));
                Register(new GxBrainLogoutTool(_login));
            }

            // Internas (ocultas al LLM, ver InternalToolNames)
            RegisterInternal(new CopyVariablesTool());
            RegisterInternal(new BuildTransactionTool());
            RegisterInternal(new DeleteObjectsTool(_recycleBin));
            RegisterInternal(new GxBrain.Nexus.Tools.Tools.Validation.ValidateInMemoryTool());
            RegisterInternal(new GxBrain.Nexus.Tools.Tools.Validation.DeleteTemporariesTool());
            RegisterInternal(new GxBrain.Nexus.Tools.Tools.Validation.CreateTempAttributesTool());
            RegisterInternal(new GxBrain.Nexus.Tools.Tools.Validation.BatchScopeTool());
        }

        private void Register(IKbTool tool)
        {
            if (_tools.ContainsKey(tool.Name))
            {
                Log.Warn($"Tool '{tool.Name}' ya registrada; se sobreescribe.");
            }
            _tools[tool.Name] = tool;
            Log.Debug($"Tool registrada: {tool.Name}");
        }

        /// <summary>Registra una tool oculta al LLM (p. ej. las que necesitan algo del plugin).</summary>
        public void RegisterInternal(IKbTool tool)
        {
            _internalTools[tool.Name] = tool;
            Log.Debug($"Tool interna registrada (oculta al LLM): {tool.Name}");
        }

        public IKbTool Get(string name)
        {
            if (_tools.TryGetValue(name, out var tool)) return tool;
            return _internalTools.TryGetValue(name, out var internalTool) ? internalTool : null;
        }

        public IReadOnlyList<IKbTool> GetAll() =>
            _tools.Values.ToList().AsReadOnly();

        /// <summary>
        /// Retorna las tools aplicables para un tipo de objeto dado.
        /// Incluye tools sin restricción de tipo.
        /// </summary>
        public IReadOnlyList<IKbTool> GetForObjectType(string objectType)
        {
            return _tools.Values
                .Where(t => t.ApplicableTypes == null
                         || t.ApplicableTypes.Contains(objectType))
                .ToList()
                .AsReadOnly();
        }

        /// <summary>
        /// Retorna las tools que requieren un Part específico.
        /// </summary>
        public IReadOnlyList<IKbTool> GetForPart(string part)
        {
            return _tools.Values
                .Where(t => t.RequiredPart != null
                         && string.Equals(t.RequiredPart, part, StringComparison.OrdinalIgnoreCase))
                .ToList()
                .AsReadOnly();
        }

        public bool Exists(string name) => _tools.ContainsKey(name) || _internalTools.ContainsKey(name);

        public bool IsInternal(string name) => _internalTools.ContainsKey(name);

        public int Count => _tools.Count;
    }
}
