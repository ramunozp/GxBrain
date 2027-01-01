using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Crud;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;
using GxGroup = Artech.Genexus.Common.Objects.Group;

namespace GxBrain.Nexus.Tools.Tools.SubtypeGroup
{
    /// <summary>
    /// Crea un SubType Group con todos sus subtipos en una sola operación: crea cada atributo subtipo
    /// (heredando el tipo de su supertipo), arma el grupo y lo graba. Si algo falla, borra lo que creó.
    /// El grupo se crea con sus subtipos porque GeneXus no graba objetos de estructura vacíos (pasa con
    /// Transaction; para Group no está verificado).
    /// </summary>
    public class CreateSubtypeGroupTool : SubtypeGroupToolBase
    {
        public override string Name => "create_subtype_group";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Crea un SubType Group (grupo de subtipos) con sus subtipos. Cada subtipo es un atributo NUEVO que " +
            "deriva de un atributo (o subtipo) existente y hereda su tipo de dato. Ej: groupName='Destino', " +
            "subtypes='DestinoPaisId:PaisId, DestinoPaisNombre:PaisNombre'. Los supertipos deben existir " +
            "(o crearse antes en el mismo plan). Para agregar subtipos a un grupo existente usa add_subtype.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("groupName",   "string", "Nombre del SubType Group (nuevo)."),
            Required("description", "string", "Descripción del grupo. Máximo 256 caracteres."),
            Required("subtypes",    "string",
                "Subtipos como 'Subtipo:Supertipo' separados por coma. Ej: 'DestinoPaisId:PaisId, DestinoPaisNombre:PaisNombre'. " +
                "Convención: prefijo de rol + nombre del supertipo."),
            Optional("module",      "string", "Módulo donde crear el grupo (nombre o ruta 'CRM.Sub').", null),
            Optional("folder",      "string", "Carpeta donde crear el grupo (nombre o ruta).", null),
            Optional(ValidateOnlyParam, "boolean", "Uso interno (validación del plan), no lo uses.", false),
            Optional(CheckKbParam,      "boolean", "Uso interno (validación del plan), no lo uses.", false),
            Optional(RollbackParam,     "boolean", "Uso interno (rollback del plan), no lo uses.", false)
        );

        public override string DescribeAction(IReadOnlyDictionary<string, object> p)
            => $"SubType Group {GetDisplayList(p, "groupName")}: {GetDisplayList(p, "subtypes")}";

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> parameters)
        {
            string groupName = GetString(parameters, "groupName")?.Trim();
            string desc      = GetString(parameters, "description");
            string raw       = GetString(parameters, "subtypes");
            bool validateOnly = GetBool(parameters, ValidateOnlyParam, false);
            bool rollback     = GetBool(parameters, RollbackParam, false);

            var specs = SubtypeSpecParser.Parse(raw, out var parseError);
            if (specs == null) return ToolResult.Fail(parseError);
            if (string.IsNullOrWhiteSpace(groupName)) return ToolResult.Fail("'groupName' es obligatorio.");
            var descError = ValidateDescriptionLength(desc, $"SubType Group '{groupName}'");
            if (descError != null) return ToolResult.Fail(descError);

            // Validación del plan sin KB: solo formato. La existencia de supertipos se comprueba al aplicar,
            // porque el plan puede crearlos en una acción anterior.
            bool checkKb = GetBool(parameters, CheckKbParam, false);
            if (validateOnly && !checkKb)
                return ToolResult.Ok(new { groupName, subtypes = specs.Select(s => s.Name + ":" + s.Supertype).ToList(), validated = true });

            var model = GetCurrentModel();
            if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            if (rollback) return Undo(model, groupName, specs, session);

            var preError = ValidateKbState(model, groupName, specs);
            if (preError != null) return ToolResult.Fail(preError);
            var placeError = ContainerPlacement.Resolve(model, parameters, out var container);
            if (placeError != null) return ToolResult.Fail(placeError);
            if (validateOnly) return ToolResult.Ok(new { groupName, validated = true, kbChecked = true });

            Log.Info($"[Sesión {session.SessionId}] create_subtype_group '{groupName}' con {specs.Count} subtipo(s).");

            var created = new List<string>();
            GxGroup group = null;
            bool groupSaved = false;
            try
            {
                var attrs = new List<GxAttribute>();
                foreach (var s in specs)
                {
                    attrs.Add(CreateSubtypeAttribute(model, s));
                    created.Add(s.Name);
                }

                group = GxGroup.Create(model);
                group.Name = groupName;
                group.Description = desc;
                foreach (var a in attrs) AddMember(group, a);
                ContainerPlacement.Assign(group, container);
                group.Save();
                groupSaved = true;
                CheckMembers(model, group, specs.Select(s => s.Name));

                Log.Info($"[SubtypeGroup] '{groupName}' creado con {attrs.Count} subtipo(s).");
                return ToolResult.Ok(DescribeGroup(group));
            }
            catch (Exception ex)
            {
                Log.Error($"Error en create_subtype_group '{groupName}'. Intentado: subtypes='{raw}' description='{desc}'. Creados antes del fallo: [{string.Join(", ", created)}].", ex);
                if (groupSaved && group != null)
                {
                    try { group.Delete(); }
                    catch (Exception dex) { Log.Error($"[SubtypeGroup] No se pudo borrar el grupo '{groupName}' tras el fallo.", dex); }
                }
                var left = Enumerable.Reverse(created).Where(n => !TryDeleteSubtypeAttribute(model, n)).ToList();
                var error = BuildSaveError($"crear SubType Group '{groupName}'", ex);
                if (left.Count > 0) error += $" No se pudieron borrar los atributos subtipo: {string.Join(", ", left)}.";
                return ToolResult.Fail(error);
            }
        }

        // Estado de la KB requerido para crear: el grupo no existe, los subtipos tampoco y los supertipos sí.
        private static string ValidateKbState(Artech.Architecture.Common.Objects.KBModel model, string groupName, List<SubtypeSpec> specs)
        {
            var nameError = ValidateNameLength(groupName, "SubType Group", model, SignificantObjectNameLengthProperty);
            if (nameError != null) return nameError;
            if (FindGroup(model, groupName) != null)
                return $"Ya existe un SubType Group '{groupName}'. Para agregarle subtipos usa add_subtype.";
            return ValidateAgainstKb(model, specs);
        }

        // Rollback del plan: borra el grupo y los atributos subtipo que creó.
        private ToolResult Undo(Artech.Architecture.Common.Objects.KBModel model, string groupName, List<SubtypeSpec> specs, SessionContext session)
        {
            Log.Info($"[Sesión {session.SessionId}] Rollback de create_subtype_group '{groupName}'.");
            var group = FindGroup(model, groupName);
            if (group != null)
            {
                try { group.Delete(); }
                catch (Exception ex)
                {
                    Log.Error($"[SubtypeGroup] Rollback: no se pudo borrar el grupo '{groupName}'.", ex);
                    return ToolResult.Fail($"Rollback: no se pudo borrar el SubType Group '{groupName}': {ex.Message}");
                }
            }
            var notDeleted = Enumerable.Reverse(specs).Where(s => !TryDeleteSubtypeAttribute(model, s.Name))
                .Select(s => s.Name).ToList();
            if (notDeleted.Count > 0)
                return ToolResult.Fail($"Rollback: no se pudieron borrar los atributos subtipo: {string.Join(", ", notDeleted)}.");
            return ToolResult.Ok(new { groupName, rolledBack = true });
        }
    }
}
