using System;
using System.Linq;
using System.Collections.Generic;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxProps = Artech.Genexus.Common.Properties;

namespace GxBrain.Nexus.Tools.Tools.UiTools
{
    /// <summary>
    /// #20 — Agrega una opción a un Menu. API real 18.15.13 (reflexión):
    /// MenuPart.Options (BaseCollection&lt;MenuOption&gt;), new MenuOption(menu),
    /// CallType = Properties.MNUOPTION.CallType_Enum, GenexusObject = new KBObjectReference(kbObject).
    /// </summary>
    public class AddMenuOptionTool : KbToolBase
    {
        public override string Name => "add_menu_option";
        public override bool IsReadOnly => false;
        public override IReadOnlyList<string> ApplicableTypes => new List<string> { "Menu" };

        public override string Description =>
            "Agrega una opción a un Menu apuntando a un objeto existente de la KB " +
            "(WebPanel, Transaction, etc.; GeneXus no permite opciones sin destino). CallType: Call o Submit.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",  "string", "Nombre del Menu"),
            Required("description",  "string", "Texto/descripción de la opción"),
            Required("targetObject", "string", "Objeto destino de la opción (ej: GxTest_WebPanel)"),
            Optional("targetType",   "string", "Tipo del objeto destino (ej: WebPanel)"),
            Optional("callType",     "string", "Tipo de llamada: Call (default) o Submit", "Call")
        );

        // Deshacer: quita las opciones con esa descripción que la llamada agregó (las más nuevas).
        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name        = GetString(parameters, "objectName");
            string description = GetString(parameters, "description");
            var model = GetCurrentModel();
            var menuPart = model == null ? null : FindObject(model, name, "Menu")?.Parts.Get<MenuPart>();
            if (menuPart == null) return null;
            int before = menuPart.Options.Cast<MenuOption>()
                .Count(o => PropertyReadBack.Matches(description, o.Description));

            return new UndoState(() =>
            {
                var current = FindObject(GetCurrentModel(), name, "Menu");
                var part = current?.Parts.Get<MenuPart>();
                if (part == null) return ToolResult.Fail($"Menu '{name}' no encontrado: no se repuso.");
                var matching = part.Options.Cast<MenuOption>()
                    .Where(o => PropertyReadBack.Matches(description, o.Description)).ToList();
                var extra = UndoSurplus.Newest(matching, UndoSurplus.Added(before, matching.Count));
                foreach (var option in extra) part.Options.Remove(option);
                if (extra.Count > 0) current.Save();
                return ToolResult.Ok(new { objectName = name, removedOptions = extra.Count });
            });
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name        = GetString(parameters, "objectName");
            string description  = GetString(parameters, "description");
            string targetObject = GetString(parameters, "targetObject");
            string targetType   = GetString(parameters, "targetType");
            string callType     = GetString(parameters, "callType", "Default");

            Log.Info($"[Sesión {session.SessionId}] add_menu_option '{name}': '{description}' → {targetObject}");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var descLenError = ValidateDescriptionLength(description, $"opción de Menu '{name}'");
                if (descLenError != null)
                    return ToolResult.Fail(descLenError);

                var obj = FindObject(model, name, "Menu");
                if (obj == null)
                    return ToolResult.Fail($"Menu '{name}' no encontrado en la KB.");

                var menuPart = obj.Parts.Get<MenuPart>();
                if (menuPart == null)
                    return ToolResult.Fail($"Menu '{name}' sin MenuPart.");

                // MenuPart.ValidateData rechaza toda opción sin objeto: validar antes de tocar la colección.
                var target = FindObject(model, targetObject, targetType);
                if (target == null)
                {
                    var typeHint = string.IsNullOrWhiteSpace(targetType) ? string.Empty : $" ({targetType})";
                    return ToolResult.Fail($"Objeto destino '{targetObject}'{typeHint} no encontrado en la KB; " +
                                           $"no se agregó la opción al Menu '{name}'.");
                }

                var option = new MenuOption(menuPart.Menu)
                {
                    Description = description,
                    CallType    = MapCallType(callType),
                    GenexusObject = new KBObjectReference(target)
                };

                int before = menuPart.Options.Count;
                menuPart.Options.Add(option);
                obj.Save();
                var savedOptions = Reread(model, obj).Parts.Get<MenuPart>()?.Options;
                var diff = new ReadBackDiff().Add("cantidad de opciones", before + 1, savedOptions?.Count)
                    .Note(savedOptions != null && savedOptions.Cast<MenuOption>().Any(o => PropertyReadBack.Matches(description, o.Description))
                        ? null : $"no hay una opción '{description}'")
                    .Result;
                if (diff != null)
                    return ReadBackFailed($"la opción del Menu '{name}'", diff,
                        () => { menuPart.Options.Remove(option); obj.Save(); });

                Log.Info($"Opción agregada a Menu '{name}'. target='{targetObject}' .");
                return ToolResult.Ok(new
                {
                    objectName   = name,
                    description,
                    targetObject,
                    callType,
                    targetApplied = true
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_menu_option '{name}'. Intentado: description='{description}' targetObject='{targetObject}' targetType='{targetType}' callType='{callType}'.", ex);
                return ToolResult.Fail(BuildSaveError($"guardar opción en Menu '{name}'", ex));
            }
        }

        private static GxProps.MNUOPTION.CallType_Enum MapCallType(string v)
        {
            switch ((v ?? "Call").Trim().ToLowerInvariant())
            {
                case "submit": return GxProps.MNUOPTION.CallType_Enum.Submit;
                default:       return GxProps.MNUOPTION.CallType_Enum.Call;
            }
        }
    }
}
