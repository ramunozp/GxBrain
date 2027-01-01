using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;
using GxGroup = Artech.Genexus.Common.Objects.Group;

namespace GxBrain.Nexus.Tools.Tools.SubtypeGroup
{
    /// <summary>
    /// Acceso al SDK compartido por las tools de SubType Group. En el SDK (GX16 y GX18, verificado por
    /// reflexión en Artech.Genexus.Common.dll) el objeto es <c>Artech.Genexus.Common.Objects.Group</c>
    /// (descriptor "Group"); sus subtipos están en <c>GroupStructure.Members</c> (GroupMember con
    /// Subtype/Supertype) y cada subtipo es un Attribute con <c>SuperType</c> apuntando a su base.
    /// </summary>
    public abstract class SubtypeGroupToolBase : KbToolBase
    {
        // Nombre del tipo en el descriptor del SDK (no "SubTypeGroup").
        public const string GroupTypeName = "Group";

        protected const string ValidateOnlyParam = "validateOnly";
        protected const string RollbackParam = "rollback";
        // Con validateOnly: además revisa la KB (grupo, subtipos y supertipos). Lo usa el rollback del plan
        // para registrar el deshacer solo si nada existe todavía.
        protected const string CheckKbParam = "checkKb";

        protected static GxGroup FindGroup(KBModel model, string name)
            => FindObject(model, name, GroupTypeName) as GxGroup;

        /// <summary>
        /// Valida contra la KB: el subtipo no existe como atributo y su supertipo sí existe (también acepta
        /// un supertipo que se crea antes en la misma lista). Devuelve el error o null.
        /// </summary>
        protected static string ValidateAgainstKb(KBModel model, IList<SubtypeSpec> specs)
        {
            var pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in specs)
            {
                var lenError = ValidateNameLength(s.Name, "subtipo", model, SignificantAttributeNameLengthProperty);
                if (lenError != null) return lenError;
                if (FindAttribute(model, s.Name) != null)
                    return $"Ya existe un atributo llamado '{s.Name}'. El subtipo es un atributo nuevo: usa otro nombre.";
                if (!pending.Contains(s.Supertype) && FindAttribute(model, s.Supertype) == null)
                    return $"El supertipo '{s.Supertype}' (de '{s.Name}') no existe en la KB como atributo ni como subtipo.";
                pending.Add(s.Name);
            }
            return null;
        }

        /// <summary>Crea y graba el atributo subtipo. El tipo de dato lo hereda del supertipo.</summary>
        protected GxAttribute CreateSubtypeAttribute(KBModel model, SubtypeSpec spec)
        {
            var super = FindAttribute(model, spec.Supertype);
            if (super == null)
                throw new InvalidOperationException($"Supertipo '{spec.Supertype}' no encontrado.");

            var attr = GxAttribute.Create(model);
            attr.Name = spec.Name;
            attr.Description = string.IsNullOrWhiteSpace(super.Description) ? spec.Name : super.Description;
            attr.SuperType = super;
            attr.Save();
            var saved = (GxAttribute)Reread(model, attr);
            if (saved.SuperType == null || !saved.SuperType.Key.Equals(super.Key))
            {
                attr.Delete();
                throw new InvalidOperationException(ReadBackDiff.FailMessage($"el subtipo '{spec.Name}'",
                    $"se pidió el supertipo '{super.Name}' y quedó '{saved.SuperType?.Name}'", true));
            }
            Log.Info($"[SubtypeGroup] Atributo subtipo '{spec.Name}' : '{super.Name}' creado.");
            return attr;
        }

        /// <summary>Lanza si el grupo releído no tiene como miembro alguno de los subtipos pedidos.</summary>
        protected static void CheckMembers(KBModel model, GxGroup group, IEnumerable<string> subtypes)
        {
            var saved = new HashSet<string>(((GxGroup)Reread(model, group)).GroupStructure.Members
                .Select(m => m.Subtype?.Name), StringComparer.OrdinalIgnoreCase);
            var missing = subtypes.Where(n => !saved.Contains(n)).ToList();
            if (missing.Count > 0)
                throw new InvalidOperationException(ReadBackDiff.FailMessage($"el SubType Group '{group.Name}'",
                    $"faltan los subtipos {string.Join(", ", missing)}", null));
        }

        /// <summary>Agrega el subtipo como miembro del grupo (no graba el grupo).</summary>
        protected static void AddMember(GxGroup group, GxAttribute subtype)
        {
            var member = new GroupMember(group.GroupStructure)
            {
                Subtype = subtype,
                Supertype = subtype.SuperType
            };
            group.GroupStructure.Members.Add(member);
        }

        /// <summary>
        /// Borra un atributo subtipo que creó la propia acción (nunca llamar con uno preexistente). No exige
        /// SuperType: al borrar el grupo o quitar el miembro el atributo deja de ser subtipo y quedaba huérfano.
        /// Loguea si falla. Devuelve false si el atributo sigue existiendo.
        /// </summary>
        protected bool TryDeleteSubtypeAttribute(KBModel model, string name)
        {
            try
            {
                var attr = FindAttribute(model, name);
                if (attr == null) return true;
                attr.Delete();
                Log.Info($"[SubtypeGroup] Atributo subtipo '{name}' borrado.");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error($"[SubtypeGroup] No se pudo borrar el subtipo '{name}'.", ex);
                return false;
            }
        }

        protected static object DescribeGroup(GxGroup group)
        {
            var members = group.GroupStructure.Members.Select(m => new
            {
                name      = m.Subtype?.Name ?? m.Name,
                supertype = m.Supertype?.Name ?? m.Subtype?.SuperType?.Name,
                description = m.Subtype?.Description
            }).ToList();
            return new
            {
                groupName   = group.Name,
                description = group.Description,
                subtypes    = members,
                count       = members.Count
            };
        }

        protected static string GetDisplayList(IReadOnlyDictionary<string, object> p, string key)
        {
            if (p == null || !p.TryGetValue(key, out var v) || v == null) return null;
            return v.ToString();
        }
    }
}
