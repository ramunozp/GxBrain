using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using Artech.Genexus.Common.Parts.SDT;
using Artech.Genexus.Common.Types;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Domains;
using GxBrain.Nexus.Tools.Tools.Parts;

namespace GxBrain.Nexus.Tools.Tools.Sdt
{
    public class AddSdtItemTool : KbToolBase
    {
        public override string Name => "add_sdt_item";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Agrega un item al nivel raíz del SDT. " +
            "Tipos soportados: primitivo (dataType), basado en Domain (basedOnDomain), o basado en otro SDT anidado (basedOnSdt). " +
            "Para SDT anidados usar basedOnSdt con el nombre del SDT (ej: 'MiSDT', 'Messages.Message').";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",    "string",  "Nombre del SDT"),
            Required("itemName",      "string",
                $"Nombre del nuevo item (PascalCase). LIMITE ESTRICTO en ESTA KB: " +
                $"{GetMaxAttributeNameLength()} caracteres (verificado contra el modelo activo ahora mismo, " +
                $"puede cambiar). Usa SIEMPRE el nombre MAS CORTO que describa el item, nunca te acerques " +
                $"a proposito al limite."),
            Optional("dataType",      "string",  "Tipo de dato primitivo: VarChar, Numeric, Date, DateTime, Boolean, GUID. Mutuamente excluyente con basedOnDomain y basedOnSdt"),
            Optional("length",        "integer", "Longitud (solo para tipos primitivos)", 0),
            Optional("basedOnDomain", "string",  "Nombre de Domain en que se basa, con o sin módulo. Mutuamente excluyente con dataType y basedOnSdt"),
            Optional("basedOnSdt",    "string",  "Nombre del SDT en que se basa este item (SDT anidado). Ej: 'MiSDT', 'Messages.Message'. Mutuamente excluyente con dataType y basedOnDomain"),
            Optional("sdtModule",    "string",  "Módulo del SDT si es built-in (ej: 'GeneXus.Common' para Messages). Omitir para SDTs custom de la KB"),
            Optional("isCollection",  "boolean", "Si el item es una colección", false),
            Required("description",   "string",  "Descripción del item. Máximo 256 caracteres — se rechaza (sin truncar) si se supera.")
        );

        public override IReadOnlyList<string> ApplicableTypes => new List<string> { "SDT" };

        // Estado previo: el item no existía en la raíz. Deshacer = quitarlo si quedó agregado (idempotente).
        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name     = GetString(parameters, "objectName");
            string itemName = GetString(parameters, "itemName");
            if (string.IsNullOrWhiteSpace(itemName)) return null;

            var model = GetCurrentModel();
            var sdt = model == null ? null : FindObject(model, name, "SDT") as SDT;
            var root = sdt?.SDTStructure?.Root;
            if (root == null) return null;
            if (root.GetItem(itemName) != null) return null; // ya existe: la acción falla sin escribir

            return new UndoState(() =>
            {
                var current = FindObject(GetCurrentModel(), name, "SDT") as SDT;
                var currentRoot = current?.SDTStructure?.Root;
                if (currentRoot == null)
                    return ToolResult.Fail($"SDT '{name}' no encontrado o sin raíz: no se quitó el item '{itemName}'.");
                var added = currentRoot.GetItem(itemName) as SDTItem;
                if (added == null)
                    return ToolResult.Ok(new { itemName, sdtName = name, removed = false });

                currentRoot.Items.Remove(added);
                current.Save();
                return ToolResult.Ok(new { itemName, sdtName = name, removed = true });
            });
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name        = GetString(parameters, "objectName");
            string itemName    = GetString(parameters, "itemName");
            string dataType    = GetString(parameters, "dataType");
            int    length      = GetInt(parameters,    "length");
            string domainName  = GetString(parameters, "basedOnDomain");
            string basedOnSdt  = GetString(parameters, "basedOnSdt");
            string sdtModule   = GetString(parameters, "sdtModule");
            bool   isColl      = GetBool(parameters,   "isCollection");
            string desc        = GetString(parameters, "description");

            if (string.IsNullOrWhiteSpace(dataType) 
                && string.IsNullOrWhiteSpace(domainName) 
                && string.IsNullOrWhiteSpace(basedOnSdt))
                return ToolResult.Fail("Debe especificar 'dataType', 'basedOnDomain' o 'basedOnSdt'.");

            Log.Info($"[Sesión {session.SessionId}] Agregando item '{itemName}' a SDT '{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var itemNameLenError = ValidateNameLength(itemName, "item de SDT", model, SignificantAttributeNameLengthProperty);
                if (itemNameLenError != null)
                    return ToolResult.Fail(itemNameLenError);
                var descLenError = ValidateDescriptionLength(desc, $"item '{itemName}'");
                if (descLenError != null)
                    return ToolResult.Fail(descLenError);

                var sdt = FindObject(model, name, "SDT") as SDT;
                if (sdt == null)
                    return ToolResult.Fail($"SDT '{name}' no encontrado en la KB.");

                var root = sdt.SDTStructure?.Root;
                if (root == null)
                    return ToolResult.Fail($"SDT '{name}' no tiene estructura raíz.");

                if (root.GetItem(itemName) != null)
                    return ToolResult.Fail($"El item '{itemName}' ya existe en SDT '{name}'.");

                SDTItem newItem;

                if (!string.IsNullOrWhiteSpace(domainName))
                {
                    var domain = AttributeProperties.FindDomain(model, domainName);
                    if (domain == null)
                        return ToolResult.Fail($"Domain '{domainName}' no encontrado en la KB.");

                    newItem = new SDTItem(sdt.SDTStructure);
                    newItem.Name = itemName;
                    newItem.DomainBasedOn = domain;
                    root.AddItem(newItem);
                }
                else if (!string.IsNullOrWhiteSpace(basedOnSdt))
                {
                    bool   resolvedIsCollection = isColl;
                    string parentName = basedOnSdt.Contains('.') ? basedOnSdt.Split('.')[0] : basedOnSdt;

                    var targetSdt = SDT.GetAll(model)
                        .FirstOrDefault(s => string.Equals(s.Name, parentName, StringComparison.OrdinalIgnoreCase));

                    bool isBuiltIn = IsKnownBuiltIn(basedOnSdt);

                    newItem = new SDTItem(sdt.SDTStructure);
                    newItem.Name = itemName;

                    string resolvedTypeText;
                    string resolvedModule;
                    bool   linkOk;

                    if (isBuiltIn || (targetSdt == null && !string.IsNullOrWhiteSpace(sdtModule)))
                    {
                        string module = !string.IsNullOrWhiteSpace(sdtModule) ? sdtModule : "GeneXus.Common";
                        resolvedModule = module;
                        // Mismos textos y orden que add_sdt_variable: en GX16 'Messages' enlaza sin módulo.
                        var textos = isBuiltIn
                            ? AddSdtVariableTool.BuiltInTypeTexts.Candidates(basedOnSdt, sdtModule)
                            : new[] { $"{basedOnSdt}, {module}" };
                        linkOk = false;
                        resolvedTypeText = null;
                        foreach (var texto in textos)
                        {
                            // Ítem nuevo en cada intento: un ParseInto fallido puede dejar el tipo a medias.
                            newItem = new SDTItem(sdt.SDTStructure) { Name = itemName, IsCollection = resolvedIsCollection };
                            if (!DataType.ParseInto(model, texto, newItem)) continue;
                            linkOk = true;
                            resolvedTypeText = texto;
                            break;
                        }
                        if (!linkOk)
                            return ToolResult.Fail(
                                $"No se pudo enlazar el tipo built-in/externo '{basedOnSdt}'. " +
                                $"Textos probados: {string.Join(" | ", textos)}. Verifique nombre y módulo.");
                    }
                    else if (targetSdt != null)
                    {
                        if (!isColl)
                            resolvedIsCollection = TryGetIsCollection(targetSdt);
                        newItem.IsCollection = resolvedIsCollection;
                        newItem.Type = eDBType.GX_SDT;
                        resolvedTypeText = basedOnSdt.Contains('.') ? basedOnSdt : targetSdt.Name;
                        resolvedModule   = targetSdt.Module?.Name ?? string.Empty;
                        linkOk = DataType.ParseInto(model, resolvedTypeText, newItem);
                        if (!linkOk)
                            return ToolResult.Fail(
                                $"No se pudo enlazar el SDT '{resolvedTypeText}'. " +
                                $"Verifique que el SDT exista en la KB.");
                    }
                    else
                    {
                        return ToolResult.Fail(
                            $"SDT '{basedOnSdt}' no encontrado en la KB. " +
                            $"Para built-in/externos especifique 'sdtModule' (ej: 'GeneXus.Common').");
                    }

                    root.AddItem(newItem);

                    if (!string.IsNullOrWhiteSpace(desc))
                        newItem.Description = desc;

                    var linkedType = newItem.Type;
                    sdt.Save();

                    var linkFailed = CheckSaved(model, sdt, newItem, linkedType, 0, resolvedIsCollection);
                    if (linkFailed != null) return linkFailed;

                    Log.Info($"add_sdt_item '{itemName}' agregado a SDT '{name}'. " +
                             $"basedOnSdt='{resolvedTypeText}', Module='{resolvedModule}', IsCollection={resolvedIsCollection}.");
                    return ToolResult.Ok(new
                    {
                        itemName    = itemName,
                        dataType    = newItem.Type.ToString(),
                        basedOnSdt  = basedOnSdt,
                        sdtModule   = resolvedModule,
                        isCollection = resolvedIsCollection,
                        sdtName     = name
                    });
                }
                else
                {
                    var edbType = MapDataType(dataType);
                    if (edbType == null)
                        return ToolResult.Fail(
                            $"Tipo de dato desconocido: '{dataType}'. Use: VarChar, Numeric, Date, DateTime, Boolean, GUID.");

                    newItem = root.AddItem(itemName, edbType.Value, length > 0 ? length : 0);
                }

                if (!string.IsNullOrWhiteSpace(desc))
                    newItem.Description = desc;

                if (isColl)
                    newItem.IsCollection = true;

                // Con dominio, el tipo y el largo los define el dominio.
                bool primitive = string.IsNullOrWhiteSpace(domainName);
                var expectedType = newItem.Type;
                sdt.Save();

                var failed = CheckSaved(model, sdt, newItem, expectedType, primitive ? length : 0, isColl ? true : (bool?)null);
                if (failed != null) return failed;

                Log.Info($"add_sdt_item '{itemName}' agregado a SDT '{name}'. Tipo={newItem.Type}, Length={newItem.Length}.");
                return ToolResult.Ok(new
                {
                    itemName = itemName,
                    dataType = newItem.Type.ToString(),
                    length   = newItem.Length,
                    sdtName  = name
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_sdt_item '{itemName}' en '{name}'. Intentado: dataType='{dataType}' length={length} basedOnDomain='{domainName}' basedOnSdt='{basedOnSdt}' sdtModule='{sdtModule}' isCollection={isColl} description='{desc}'.", ex);
                return ToolResult.Fail(BuildSaveError($"agregar el item '{itemName}' al SDT '{name}'", ex));
            }
        }

        private static eDBType? MapDataType(string dataType)
        {
            switch (dataType?.ToLowerInvariant())
            {
                case "varchar":  return eDBType.VARCHAR;
                case "numeric":  return eDBType.NUMERIC;
                case "date":     return eDBType.DATE;
                case "datetime": return eDBType.DATETIME;
                case "boolean":  return eDBType.Boolean;
                case "guid":     return eDBType.GUID;
                default:         return null;
            }
        }

        // Relee el item agregado; si no quedó como se pidió, lo quita.
        private ToolResult CheckSaved(Artech.Architecture.Common.Objects.KBModel model, SDT sdt, SDTItem added,
            eDBType type, int length, bool? isCollection)
        {
            var saved = ((SDT)Reread(model, sdt)).SDTStructure?.Root?.GetItem(added.Name) as SDTItem;
            var diff = new ReadBackDiff().Note(saved == null ? "el item no quedó en la estructura" : null);
            if (saved != null)
            {
                diff.Note(new DataTypeSpec { Type = type, Length = length > 0 ? length : (int?)null }
                    .Mismatch(saved.Type, saved.Length, 0, false));
                if (isCollection != null) diff.Add("colección", isCollection, saved.IsCollection);
            }
            if (diff.Result == null) return null;
            return ReadBackFailed($"el item '{added.Name}' del SDT '{sdt.Name}'", diff.Result, saved == null ? (Action)null : () =>
            {
                sdt.SDTStructure.Root.Items.Remove(added);
                sdt.Save();
            });
        }

        private bool TryGetIsCollection(SDT sdt)
        {
            try
            {
                var root = sdt?.SDTStructure?.Root;
                if (root != null)
                    return root.GetPropertyValue<bool>("AttCollection");
            }
            catch (Exception ex)
            {
                Log.Warn($"TryGetIsCollection falló en '{sdt?.Name}': {ex.Message}");
            }
            if (string.IsNullOrWhiteSpace(sdt?.Name)) return false;
            string n = sdt.Name;
            return n.EndsWith("s", StringComparison.OrdinalIgnoreCase)
                && !n.EndsWith("ness", StringComparison.OrdinalIgnoreCase)
                && !n.EndsWith("ss", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsKnownBuiltIn(string sdtName)
        {
            if (string.IsNullOrWhiteSpace(sdtName)) return false;
            string root = sdtName.Split('.')[0];
            return string.Equals(root, "Messages", StringComparison.OrdinalIgnoreCase);
        }
    }
}
