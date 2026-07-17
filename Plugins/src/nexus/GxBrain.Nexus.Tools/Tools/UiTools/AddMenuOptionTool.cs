using System;
using System.Collections.Generic;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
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
            "Agrega una opción a un Menu, opcionalmente apuntando a un objeto de la KB " +
            "(WebPanel, Transaction, etc.). CallType: Default, Popup, Replace, Push, Callout.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",  "string", "Nombre del Menu"),
            Required("description",  "string", "Texto/descripción de la opción"),
            Optional("targetObject", "string", "Objeto destino de la opción (ej: GxTest_WebPanel)"),
            Optional("targetType",   "string", "Tipo del objeto destino (ej: WebPanel)"),
            Optional("callType",     "string", "Tipo de llamada: Call (default) o Submit", "Call")
        );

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

                var option = new MenuOption(menuPart.Menu)
                {
                    Description = description,
                    CallType    = MapCallType(callType)
                };

                bool targetApplied = false;
                if (!string.IsNullOrWhiteSpace(targetObject))
                {
                    var target = FindObject(model, targetObject, targetType);
                    if (target != null)
                    {
                        option.GenexusObject = new KBObjectReference(target);
                        targetApplied = true;
                    }
                }

                menuPart.Options.Add(option);
                obj.Save();

                Log.Info($"Opción agregada a Menu '{name}'. target='{targetObject}' aplicado={targetApplied}.");
                return ToolResult.Ok(new
                {
                    objectName   = name,
                    description,
                    targetObject,
                    callType,
                    targetApplied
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
