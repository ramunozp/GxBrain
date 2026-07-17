using System;
using System.Collections.Generic;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts.SDT;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Sdt
{
    public class AddSdtLevelTool : KbToolBase
    {
        public override string Name => "add_sdt_level";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Agrega un sub-nivel (coleccion o estructura anidada) a un SDT. " +
            "El nivel puede ser coleccion (isCollection=true, con collectionItemName) o estructura simple. " +
            "Para anidar mas niveles, usar el parentLevelName para indicar bajo que nivel existente se agrega.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",       "string",  "Nombre del SDT"),
            Required("levelName",        "string",  "Nombre del sub-nivel (PascalCase)"),
            Optional("isCollection",     "boolean", "Si el nivel es una coleccion", true),
            Optional("collectionItemName","string", "Nombre singular del item de coleccion (ej: 'Item', 'SubItem')"),
            Optional("parentLevelName",  "string",  "Nombre del nivel padre donde agregar. Si se omite, se agrega en la raiz")
        );

        public override IReadOnlyList<string> ApplicableTypes => new List<string> { "SDT" };

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name             = GetString(parameters, "objectName");
            string levelName        = GetString(parameters, "levelName");
            bool   isCollection     = GetBool(parameters, "isCollection", true);
            string collectionName   = GetString(parameters, "collectionItemName");
            string parentLevelName  = GetString(parameters, "parentLevelName");

            Log.Info($"[Sesión {session.SessionId}] Agregando sub-nivel '{levelName}' a SDT '{name}'.");

            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var sdt = FindObject(model, name, "SDT") as Artech.Genexus.Common.Objects.SDT;
                if (sdt == null)
                    return ToolResult.Fail($"SDT '{name}' no encontrado en la KB.");

                var root = sdt.SDTStructure.Root as SDTLevel;
                if (root == null)
                    return ToolResult.Fail($"SDT '{name}' no tiene nivel raiz.");

                SDTLevel parent = root;
                if (!string.IsNullOrWhiteSpace(parentLevelName))
                {
                    parent = FindLevelByName(root, parentLevelName);
                    if (parent == null)
                        return ToolResult.Fail($"Nivel padre '{parentLevelName}' no encontrado en SDT '{name}'.");
                }

                if (parent.GetItem(levelName) != null)
                    return ToolResult.Fail($"Ya existe un item/nivel '{levelName}' en '{parent.Name ?? name}'.");

                SDTLevel newLevel;
                if (!string.IsNullOrWhiteSpace(collectionName))
                    newLevel = parent.AddLevel(levelName, collectionName);
                else
                    newLevel = parent.AddLevel(levelName, isCollection);

                sdt.Save();

                Log.Info($"Sub-nivel '{levelName}' agregado a SDT '{name}'. isCollection={newLevel.IsCollection}.");
                return ToolResult.Ok(new
                {
                    levelName         = levelName,
                    sdtName           = name,
                    isCollection      = newLevel.IsCollection,
                    collectionItemName = newLevel.CollectionItemName,
                    parentLevel       = parent.Name ?? "(raiz)"
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_sdt_level '{levelName}' en '{name}'. Intentado: isCollection={isCollection} collectionItemName='{collectionName}' parentLevelName='{parentLevelName}'.", ex);
                throw;
            }
        }

        private static SDTLevel FindLevelByName(SDTLevel level, string targetName)
        {
            if (string.Equals(level.Name, targetName, StringComparison.OrdinalIgnoreCase))
                return level;

            foreach (var i in level.Items)
            {
                var subLevel = i as SDTLevel;
                if (subLevel != null)
                {
                    var found = FindLevelByName(subLevel, targetName);
                    if (found != null) return found;
                }
            }

            return null;
        }
    }
}
