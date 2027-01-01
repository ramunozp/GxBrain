using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;

namespace GxBrain.Nexus.Tools.Tools.SubtypeGroup
{
    /// <summary>
    /// Agrega un subtipo a un SubType Group existente: crea el atributo subtipo, lo suma a los miembros
    /// del grupo y graba. Si el grabado del grupo falla, borra el atributo que creó.
    /// </summary>
    public class AddSubtypeTool : SubtypeGroupToolBase
    {
        public override string Name => "add_subtype";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Agrega un subtipo a un SubType Group existente. El subtipo es un atributo NUEVO que deriva de " +
            "'supertype' (atributo o subtipo existente) y hereda su tipo de dato. Para crear el grupo usa create_subtype_group.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("groupName",   "string", "Nombre del SubType Group existente."),
            Required("subtypeName", "string", "Nombre del subtipo nuevo. Convención: prefijo de rol + nombre del supertipo."),
            Required("supertype",   "string", "Atributo o subtipo existente del que deriva."),
            Optional(ValidateOnlyParam, "boolean", "Uso interno (validación del plan), no lo uses.", false),
            Optional(CheckKbParam,      "boolean", "Uso interno (validación del plan), no lo uses.", false),
            Optional(RollbackParam,     "boolean", "Uso interno (rollback del plan), no lo uses.", false)
        );

        public override string DescribeAction(IReadOnlyDictionary<string, object> p)
            => $"Subtipo {GetDisplayList(p, "subtypeName")} : {GetDisplayList(p, "supertype")} en {GetDisplayList(p, "groupName")}";

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> parameters)
        {
            string groupName = GetString(parameters, "groupName")?.Trim();
            var spec = new SubtypeSpec
            {
                Name      = GetString(parameters, "subtypeName")?.Trim(),
                Supertype = GetString(parameters, "supertype")?.Trim()
            };
            bool validateOnly = GetBool(parameters, ValidateOnlyParam, false);
            bool rollback     = GetBool(parameters, RollbackParam, false);

            if (string.IsNullOrWhiteSpace(groupName)) return ToolResult.Fail("'groupName' es obligatorio.");
            var formatError = SubtypeSpecParser.Validate(new List<SubtypeSpec> { spec });
            if (formatError != null) return ToolResult.Fail(formatError);
            bool checkKb = GetBool(parameters, CheckKbParam, false);
            if (validateOnly && !checkKb)
                return ToolResult.Ok(new { groupName, subtypeName = spec.Name, supertype = spec.Supertype, validated = true });

            var model = GetCurrentModel();
            if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            var group = FindGroup(model, groupName);
            if (rollback) return Undo(model, group, groupName, spec.Name, session);
            if (group == null)
                return ToolResult.Fail($"SubType Group '{groupName}' no encontrado. Para crearlo usa create_subtype_group.");

            var kbError = ValidateAgainstKb(model, new List<SubtypeSpec> { spec });
            if (kbError != null) return ToolResult.Fail(kbError);
            if (validateOnly) return ToolResult.Ok(new { groupName, subtypeName = spec.Name, validated = true, kbChecked = true });

            Log.Info($"[Sesión {session.SessionId}] add_subtype '{spec.Name}:{spec.Supertype}' en '{groupName}'.");

            bool attrCreated = false;
            try
            {
                var attr = CreateSubtypeAttribute(model, spec);
                attrCreated = true;
                AddMember(group, attr);
                group.Save();
                CheckMembers(model, group, new[] { spec.Name });
                Log.Info($"[SubtypeGroup] Subtipo '{spec.Name}' agregado a '{groupName}'.");
                return ToolResult.Ok(DescribeGroup(group));
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_subtype '{spec.Name}:{spec.Supertype}' en '{groupName}'.", ex);
                // El grupo no se grabó: quitar el miembro de la instancia en memoria para no dejarla inconsistente.
                try { group.GroupStructure.Members.RemoveAll(m => string.Equals(m?.Subtype?.Name, spec.Name, StringComparison.OrdinalIgnoreCase)); }
                catch (Exception exMem) { Log.Warn($"add_subtype: no se pudo quitar '{spec.Name}' del grupo en memoria: {exMem.Message}"); }
                var error = BuildSaveError($"agregar el subtipo '{spec.Name}' a '{groupName}'", ex);
                if (attrCreated && !TryDeleteSubtypeAttribute(model, spec.Name))
                    error += $" No se pudo borrar el atributo subtipo: {spec.Name}.";
                return ToolResult.Fail(error);
            }
        }

        // Rollback del plan: quita el miembro del grupo, graba y borra el atributo subtipo.
        private ToolResult Undo(Artech.Architecture.Common.Objects.KBModel model, Artech.Genexus.Common.Objects.Group group,
            string groupName, string subtypeName, SessionContext session)
        {
            Log.Info($"[Sesión {session.SessionId}] Rollback de add_subtype '{subtypeName}' en '{groupName}'.");
            if (group != null)
            {
                try
                {
                    var removed = group.GroupStructure.Members.RemoveAll(m =>
                        string.Equals(m.Subtype?.Name, subtypeName, StringComparison.OrdinalIgnoreCase));
                    if (removed > 0) group.Save();
                }
                catch (Exception ex)
                {
                    Log.Error($"[SubtypeGroup] Rollback: no se pudo quitar '{subtypeName}' de '{groupName}'.", ex);
                    return ToolResult.Fail($"Rollback: no se pudo quitar el subtipo '{subtypeName}' de '{groupName}': {ex.Message}");
                }
            }
            if (!TryDeleteSubtypeAttribute(model, subtypeName))
                return ToolResult.Fail($"Rollback: no se pudo borrar el atributo subtipo: {subtypeName}.");
            return ToolResult.Ok(new { groupName, subtypeName, rolledBack = true });
        }
    }
}
