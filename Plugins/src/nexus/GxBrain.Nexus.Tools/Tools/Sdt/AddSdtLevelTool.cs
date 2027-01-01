using System;
using System.Collections.Generic;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts.SDT;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;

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

        // Estado previo: el nivel no existía bajo el padre. Deshacer = quitarlo si quedó agregado (idempotente).
        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name            = GetString(parameters, "objectName");
            string levelName       = GetString(parameters, "levelName");
            string parentLevelName = GetString(parameters, "parentLevelName");
            if (string.IsNullOrWhiteSpace(levelName)) return null;

            var model = GetCurrentModel();
            var sdt = model == null ? null : FindObject(model, name, "SDT") as Artech.Genexus.Common.Objects.SDT;
            var root = sdt?.SDTStructure?.Root as SDTLevel;
            if (root == null) return null;
            var parent = string.IsNullOrWhiteSpace(parentLevelName) ? root : FindLevelByName(root, parentLevelName);
            if (parent == null || parent.GetItem(levelName) != null) return null; // sin padre o ya existe

            return new UndoState(() =>
            {
                var current = FindObject(GetCurrentModel(), name, "SDT") as Artech.Genexus.Common.Objects.SDT;
                var currentRoot = current?.SDTStructure?.Root as SDTLevel;
                if (currentRoot == null)
                    return ToolResult.Fail($"SDT '{name}' no encontrado o sin nivel raíz: no se quitó '{levelName}'.");
                var currentParent = string.IsNullOrWhiteSpace(parentLevelName) ? currentRoot : FindLevelByName(currentRoot, parentLevelName);
                if (currentParent == null)
                    return ToolResult.Fail($"Nivel padre '{parentLevelName}' no encontrado en SDT '{name}': no se quitó '{levelName}'.");
                var added = currentParent.GetItem(levelName) as SDTLevel;
                if (added == null)
                    return ToolResult.Ok(new { levelName, sdtName = name, removed = false });

                currentParent.Items.Remove(added);
                current.Save();
                return ToolResult.Ok(new { levelName, sdtName = name, removed = true });
            });
        }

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

                bool expectedCollection = newLevel.IsCollection;
                sdt.Save();

                var savedRoot = ((Artech.Genexus.Common.Objects.SDT)Reread(model, sdt)).SDTStructure.Root as SDTLevel;
                var savedParent = savedRoot == null || string.IsNullOrWhiteSpace(parentLevelName)
                    ? savedRoot : FindLevelByName(savedRoot, parentLevelName);
                var savedLevel = savedParent?.GetItem(levelName) as SDTLevel;
                var diff = new ReadBackDiff().Note(savedLevel == null ? "el nivel no quedó en la estructura" : null);
                if (savedLevel != null) diff.Add("colección", expectedCollection, savedLevel.IsCollection);
                if (diff.Result != null)
                    return ReadBackFailed($"el nivel '{levelName}' del SDT '{name}'", diff.Result,
                        savedLevel == null ? (Action)null : () => { parent.Items.Remove(newLevel); sdt.Save(); });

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
                return ToolResult.Fail(BuildSaveError($"agregar el nivel '{levelName}' al SDT '{name}'", ex));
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
