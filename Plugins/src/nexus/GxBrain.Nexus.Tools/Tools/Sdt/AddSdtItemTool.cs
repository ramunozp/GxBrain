using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using Artech.Genexus.Common.Parts.SDT;
using Artech.Genexus.Common.Types;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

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
            Optional("basedOnDomain", "string",  "Nombre de Domain en que se basa. Mutuamente excluyente con dataType y basedOnSdt"),
            Optional("basedOnSdt",    "string",  "Nombre del SDT en que se basa este item (SDT anidado). Ej: 'MiSDT', 'Messages.Message'. Mutuamente excluyente con dataType y basedOnDomain"),
            Optional("sdtModule",    "string",  "Módulo del SDT si es built-in (ej: 'GeneXus.Common' para Messages). Omitir para SDTs custom de la KB"),
            Optional("isCollection",  "boolean", "Si el item es una colección", false),
            Required("description",   "string",  "Descripción del item. Máximo 256 caracteres — se rechaza (sin truncar) si se supera.")
        );

        public override IReadOnlyList<string> ApplicableTypes => new List<string> { "SDT" };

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
                    var domain = Domain.GetAll(model)
                        .FirstOrDefault(d => string.Equals(d.Name, domainName, StringComparison.OrdinalIgnoreCase));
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
                        newItem.IsCollection = resolvedIsCollection;
                        resolvedTypeText      = $"{basedOnSdt}, {module}";
                        resolvedModule        = module;
                        linkOk = DataType.ParseInto(model, resolvedTypeText, newItem);
                        if (!linkOk)
                            return ToolResult.Fail(
                                $"No se pudo enlazar el tipo built-in/externo '{resolvedTypeText}'. " +
                                $"Verifique nombre y módulo.");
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

                    sdt.Save();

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

                sdt.Save();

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
                throw;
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
