using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Crud;
using GxBrain.Nexus.Tools.Tools.Transaction;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;
using GxTransaction = Artech.Genexus.Common.Objects.Transaction;

namespace GxBrain.Nexus.Tools.Tools.Validation
{
    /// <summary>
    /// Arma sin grabar el objeto que resultaría de las acciones de un grupo: Procedure (nuevo o copia de uno
    /// existente, sin tocar el real) o Transaction nueva. null + Reason cuando no lo sabe reproducir.
    /// Lo único que graba son los atributos nuevos, con nombre temporal (ver <see cref="TemporaryAttributes"/>).
    /// Hereda de KbToolBase solo para usar sus helpers y validaciones; no es una tool.
    /// </summary>
    internal sealed class InMemoryObjectBuilder : KbToolBase
    {
        private static readonly HashSet<string> PredefinedEvents =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Start", "Refresh", "Load", "After Trn", "Exit" };

        // Identidad y ubicación: se asignan aparte.
        private static readonly HashSet<string> IdentityProperties =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Name", "Description", "Module", "Folder", "Parent" };

        private readonly KBModel _model;
        private readonly HashSet<GxAttribute> _newAttributes = new HashSet<GxAttribute>();

        private readonly TemporaryAttributes _temporaries;

        public InMemoryObjectBuilder(KBModel model, TemporaryAttributes temporaries)
        {
            _model = model;
            _temporaries = temporaries;
        }

        public override string Name => DryRunSupport.ValidateInMemory;
        public override string Description => string.Empty;
        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> parameters)
            => ToolResult.Fail("No es una tool ejecutable.");

        public string Reason { get; private set; }

        public KBObject Build(string name, string type, IList<ToolCallEntry> actions)
        {
            var create = actions.FirstOrDefault(a => ToolNameNormalizer.Normalize(a.Tool) == "create_object");
            KBObject obj = create != null ? CreateNew(name, type, create) : CopyProcedure(name, type);
            if (obj == null) return null;
            if (create != null) Place(obj, create);

            foreach (var a in actions)
            {
                bool applied;
                switch (ToolNameNormalizer.Normalize(a.Tool))
                {
                    case "create_object":
                    case "move_object_to_folder": applied = true; break; // la ubicación no afecta la validación
                    case "add_transaction_attribute": applied = AddAttribute(obj as GxTransaction, a); break;
                    case "add_transaction_level": applied = AddLevel(obj as GxTransaction, a); break;
                    // La tabla no existe sin Save: se revisa aparte (InMemoryIndexValidator).
                    case "table_manage_index": applied = obj is GxTransaction || Fail("indice-sin-transaccion"); break;
                    case "add_variable": applied = AddVariable(obj, a); break;
                    case "set_part_content": applied = SetPart(obj, Read(a, "partName"), Read(a, "content") ?? string.Empty); break;
                    case "add_rule": applied = AddRule(obj, Read(a, "rule")); break;
                    case "add_event": applied = AddEvent(obj, Read(a, "eventName"), Read(a, "eventCode")); break;
                    default: applied = Fail("accion-no-soportada"); break;
                }
                if (!applied) return null;
            }
            // Al final: una regla puede venir antes que el atributo que nombra.
            if (obj is GxTransaction)
            {
                var rules = obj.Parts.Get<RulesPart>();
                rules.Source = _temporaries.ToTemp(rules.Source);
                var events = obj.Parts.Get<EventsPart>();
                events.Source = _temporaries.ToTemp(events.Source);
            }
            return obj;
        }

        // Valida en el módulo de destino si ya existe; si lo crea el mismo plan, queda en la raíz.
        private void Place(KBObject obj, ToolCallEntry create)
        {
            var error = ContainerPlacement.Resolve(_model, create.Parameters, out var container);
            if (error == null) ContainerPlacement.Assign(obj, container);
            else Log.Debug($"[InMemory] '{obj.Name}' se valida en la raíz: {error}");
        }

        private KBObject CreateNew(string name, string type, ToolCallEntry create)
        {
            // Mismo tipo que create_object: el alias "Panel" se resuelve según la plataforma de la KB.
            type = CreateObjectTool.ResolveRequestedType(_model, type, out _);
            var desc = Read(create, "description") ?? $"{type} para {name}";
            if (ValidateDescriptionLength(desc, $"{type} '{name}'") != null
                || CreateObjectTool.CheckNew(_model, name, type, false) != null)
                return Reject("prevalidacion-create");

            if (string.Equals(type, "Procedure", StringComparison.OrdinalIgnoreCase))
                return new Procedure(_model) { Name = name, Description = desc };
            if (string.Equals(type, "Module", StringComparison.OrdinalIgnoreCase))
                return new Artech.Architecture.Common.Objects.Module(_model)
                {
                    Name = name,
                    Description = desc,
                    Module = Artech.Architecture.Common.Objects.Module.GetRoot(_model)
                };
            if (!string.Equals(type, "Transaction", StringComparison.OrdinalIgnoreCase))
                return Reject("tipo-no-soportado");

            var key = FindObject(_model, name + "Id", "Attribute") as GxAttribute;
            var current = _temporaries.Current(name + "Id");
            if (key == null && _temporaries.IsShared(current))
            {
                key = FindAttribute(_model, current);
                if (key == null) return Reject("atributo-compartido-ausente");
            }
            if (key == null)
            {
                key = _temporaries.New(name + "Id");
                if (key == null) return Reject("sin-nombre-temporal");
                key.Description = "Identificador de " + name;
                _temporaries.Save(key);
                _newAttributes.Add(key);
            }
            var trn = GxTransaction.Create(_model);
            trn.Name = name;
            trn.Description = desc;
            trn.Structure.Root.AddAttribute(key).IsKey = true;
            return trn;
        }

        // Copia privada: modificar la instancia real (cacheada por el SDK) dejaría cambios sin grabar en ella.
        private KBObject CopyProcedure(string name, string type)
        {
            var source = string.Equals(type, "Procedure", StringComparison.OrdinalIgnoreCase)
                ? GetLiveKbObject(_model, name, type) as Procedure : null;
            if (source == null) return Reject("objeto-no-copiable");

            // El layout solo se puede copiar serializándolo: con uno propio se valida con temporales.
            var layout = source.Parts.Get<LayoutPart>();
            if (layout != null && !layout.IsDefault) return Reject("layout-no-copiable");

            var copy = new Procedure(_model) { Name = source.Name, Description = source.Description };
            copy.Module = source.Module;
            if (!CopyProperties(source, copy)) return Reject("propiedades-no-copiables");
            var from = source.Parts.Get<VariablesPart>();
            var to = copy.Parts.Get<VariablesPart>();
            foreach (var v in from.Variables.Cast<Variable>().ToList())
            {
                if (v.IsStandard || string.IsNullOrWhiteSpace(v.Name) || HasVariable(to, v.Name)) continue;
                to.Add(v.Clone(to));
            }
            copy.Parts.Get<ProcedurePart>().Source = source.Parts.Get<ProcedurePart>().Source;
            copy.Parts.Get<RulesPart>().Source = source.Parts.Get<RulesPart>().Source;
            copy.Parts.Get<ConditionsPart>().Source = source.Parts.Get<ConditionsPart>().Source;
            return copy;
        }

        // Propiedades cambiadas por el usuario (protocolo de llamada, programa principal...): afectan la validación.
        private bool CopyProperties(KBObject source, KBObject copy)
        {
            foreach (var property in source.Properties.ToList())
            {
                if (property.IsDefault || IdentityProperties.Contains(property.Name)) continue;
                try { copy.SetPropertyValue(property.Name, property.Value); }
                catch (Exception ex)
                {
                    Log.Warn($"No se pudo copiar la propiedad '{property.Name}' de '{source.Name}': {ex.Message}");
                    return false;
                }
            }
            return true;
        }

        private bool AddAttribute(GxTransaction trn, ToolCallEntry a)
        {
            var attrName = Read(a, "attributeName");
            if (trn == null || attrName == null) return Fail("atributo-sin-destino");
            // El dominio lo asigna la tool real: con temporales.
            if (Read(a, "basedOnDomain") != null) return Fail("atributo-con-dominio");
            var dataType = Read(a, "dataType");
            int.TryParse(Read(a, "length"), out var length);
            int.TryParse(Read(a, "decimals"), out var decimals);
            var p = (IReadOnlyDictionary<string, object>)a.Parameters;
            bool isKey = GetBool(p, "isPrimaryKey");
            var nullable = GetBool(p, "isNullable")
                ? TableAttribute.IsNullableValue.True : TableAttribute.IsNullableValue.False;
            int.TryParse(Read(a, "levelIndex"), out var levelIndex);
            var levels = trn.Structure.GetLevels().ToList();
            if (levelIndex < 0 || levelIndex >= levels.Count) return Fail("nivel-inexistente");
            var level = levels[levelIndex];

            // Solo los atributos directos del nivel: GetAttribute también busca en los subniveles.
            var current = _temporaries.Current(attrName);
            var atLevel = level.Attributes.FirstOrDefault(x =>
                string.Equals(x.Attribute.Name, current, StringComparison.OrdinalIgnoreCase));
            if (atLevel != null)
            {
                if (p.ContainsKey("isPrimaryKey")) atLevel.IsKey = isKey;
                if (p.ContainsKey("isNullable")) atLevel.IsNullable = nullable;
                if (dataType == null && length <= 0 && !p.ContainsKey("decimals") && !p.ContainsKey("autonumber")) return true;
                // Los compartidos ya se grabaron con el tipo que pide el plan.
                if (_temporaries.IsShared(atLevel.Attribute.Name)) return true;
                // Cambiar el tipo de un atributo que ya existe tocaría el objeto real.
                if (!_newAttributes.Contains(atLevel.Attribute)) return Fail("modifica-atributo-existente");
                if (!SetType(atLevel.Attribute, dataType, length, decimals)) return false;
                if (!SetAutonumber(atLevel.Attribute, p, atLevel.IsKey)) return false;
                _temporaries.Save(atLevel.Attribute);
                return true;
            }

            var attr = FindAttribute(_model, _temporaries.Current(attrName));
            if (attr == null)
            {
                var desc = Read(a, "description") ?? $"Atributo {attrName} en {trn.Name}";
                if (dataType == null
                    || ValidateNameLength(attrName, "atributo", _model, SignificantAttributeNameLengthProperty) != null
                    || ValidateDescriptionLength(desc, $"atributo '{attrName}'") != null)
                    return Fail("prevalidacion-atributo");
                attr = _temporaries.New(attrName);
                if (attr == null) return Fail("sin-nombre-temporal");
                if (!SetType(attr, dataType, length, decimals)) return false;
                attr.Description = desc;
                if (!SetAutonumber(attr, p, isKey)) return false;
                _temporaries.Save(attr);
                _newAttributes.Add(attr);
            }
            else if (p.ContainsKey("autonumber") && !_temporaries.IsShared(attr.Name))
            {
                // Atributo que ya existe: ponerle autonumeración tocaría el objeto real.
                return Fail("modifica-atributo-existente");
            }

            var added = level.AddAttribute(attr);
            added.IsKey = isKey;
            added.IsNullable = nullable;
            return true;
        }

        // Misma construcción que AddTransactionLevelTool: nivel bajo el padre y su atributo clave, sin Save.
        private bool AddLevel(GxTransaction trn, ToolCallEntry a)
        {
            var levelName = Read(a, "levelName");
            var attrName = Read(a, "keyAttributeName");
            if (trn == null || levelName == null || attrName == null) return Fail("nivel-sin-datos");
            int.TryParse(Read(a, "parentLevelIndex"), out var parentIndex);
            var levels = trn.Structure.GetLevels().ToList();
            if (parentIndex < 0 || parentIndex >= levels.Count) return Fail("nivel-inexistente");
            if (levels.Any(l => string.Equals(l.Name, levelName, StringComparison.OrdinalIgnoreCase)))
                return Fail("nivel-duplicado");

            var attr = FindAttribute(_model, _temporaries.Current(attrName));
            if (attr == null)
            {
                var desc = Read(a, "description") ?? $"Nivel {levelName} en {trn.Name}";
                if (ValidateNameLength(attrName, "atributo", _model, SignificantAttributeNameLengthProperty) != null
                    || ValidateDescriptionLength(desc, $"atributo '{attrName}'") != null)
                    return Fail("prevalidacion-atributo");
                var type = MapDataType(Read(a, "dataType") ?? "Numeric");
                if (type == null) return Fail("tipo-de-dato-desconocido");
                int.TryParse(Read(a, "length"), out var length);
                int.TryParse(Read(a, "decimals"), out var decimals);
                // El largo por defecto es solo para Numeric: en otros tipos queda el del SDK.
                if (length <= 0 && type.Value == eDBType.NUMERIC) length = 4;
                attr = _temporaries.New(attrName);
                if (attr == null) return Fail("sin-nombre-temporal");
                attr.Type = type.Value;
                if (length > 0) attr.Length = length;
                if (decimals > 0) attr.Decimals = decimals;
                attr.Description = desc;
                _temporaries.Save(attr);
                _newAttributes.Add(attr);
            }

            var parent = levels[parentIndex];
            var child = new TransactionLevel(parent) { Name = levelName };
            parent.AddLevel(child);
            child.AddAttribute(attr).IsKey = true;
            return true;
        }

        private bool SetType(GxAttribute attr, string dataType, int length, int decimals)
        {
            if (dataType != null)
            {
                var type = MapDataType(dataType);
                if (type == null) return Fail("tipo-de-dato-desconocido");
                attr.Type = type.Value;
            }
            if (length > 0) attr.Length = length;
            if (decimals > 0) attr.Decimals = decimals;
            return true;
        }

        private bool SetAutonumber(GxAttribute attr, IReadOnlyDictionary<string, object> p, bool isKey)
        {
            if (!p.ContainsKey("autonumber")) return true;
            bool autonumber = GetBool(p, "autonumber");
            if (autonumber && AutonumberRule.Check(attr.Name, isKey, attr.Type == eDBType.NUMERIC, attr.Decimals) != null)
                return Fail("autonumber-no-aplica");
            attr.SetPropertyValue(AutonumberRule.PropertyName, autonumber);
            return true;
        }

        private bool AddVariable(KBObject obj, ToolCallEntry a)
        {
            var name = Read(a, "variableName");
            var vp = obj.Parts.Get<VariablesPart>();
            if (name == null || vp == null || HasVariable(vp, name)) return Fail("prevalidacion-variable");
            var desc = Read(a, "description") ?? $"Variable &{name} para {obj.Name}";
            if (ValidateNameLength(name, "variable", _model, SignificantAttributeNameLengthProperty) != null
                || ValidateDescriptionLength(desc, $"variable '&{name}'") != null)
                return Fail("prevalidacion-variable");

            var variable = new Variable(vp) { Name = name, Description = desc };
            var attribute = Read(a, "basedOnAttribute");
            var domain = Read(a, "basedOnDomain");
            int.TryParse(Read(a, "length"), out var length);
            int.TryParse(Read(a, "decimals"), out var decimals);
            if (attribute != null)
            {
                var found = FindAttribute(_model, _temporaries.Current(attribute));
                if (found == null) return Fail("atributo-base-no-encontrado");
                variable.AttributeBasedOn = found;
            }
            else if (domain != null)
            {
                var found = Domains.AttributeProperties.FindDomain(_model, domain);
                if (found == null) return Fail("dominio-no-encontrado");
                variable.DomainBasedOn = found;
            }
            else
            {
                var type = MapDataType(Read(a, "dataType"));
                if (type == null) return Fail("tipo-de-dato-desconocido");
                variable.Type = type.Value;
                if (length > 0) variable.Length = length;
            }
            if (decimals > 0) variable.Decimals = decimals;
            vp.Variables.Add(variable);
            return true;
        }

        private bool SetPart(KBObject obj, string partName, string content)
        {
            ISource part = null;
            if (partName == Registry.GxPart.Source) part = obj.Parts.Get<ProcedurePart>();
            else if (partName == Registry.GxPart.Rules) part = obj.Parts.Get<RulesPart>();
            else if (partName == Registry.GxPart.Events) part = obj.Parts.Get<EventsPart>();
            if (part == null) return Fail("part-no-soportada");
            part.Source = content;
            return true;
        }

        private bool AddRule(KBObject obj, string rule)
        {
            var part = obj.Parts.Get<RulesPart>();
            if (part == null || rule == null) return Fail("part-no-soportada");
            part.Source = (part.Source ?? string.Empty).TrimEnd() + "\n" + rule;
            return true;
        }

        private bool AddEvent(KBObject obj, string eventName, string code)
        {
            var part = obj.Parts.Get<EventsPart>();
            if (part == null || eventName == null || code == null) return Fail("part-no-soportada");
            var normalized = eventName.Trim('\'');
            var label = PredefinedEvents.Contains(normalized) ? normalized : $"'{normalized}'";
            part.Source = (part.Source ?? string.Empty).TrimEnd() + $"\nEvent {label}\n{code}\nEndEvent\n";
            return true;
        }

        private static bool HasVariable(VariablesPart vp, string name)
            => vp.Variables.Cast<Variable>().ToList()
                .Any(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));

        internal static eDBType? MapDataType(string dataType)
        {
            switch (dataType?.ToLowerInvariant())
            {
                case "varchar": return eDBType.VARCHAR;
                case "numeric": return eDBType.NUMERIC;
                case "date": return eDBType.DATE;
                case "datetime": return eDBType.DATETIME;
                case "boolean": return eDBType.Boolean;
                case "guid": return eDBType.GUID;
                default: return null;
            }
        }

        private bool Fail(string reason)
        {
            Reason = reason;
            return false;
        }

        private KBObject Reject(string reason)
        {
            Reason = reason;
            return null;
        }

        private static string Read(ToolCallEntry a, string key)
        {
            if (a?.Parameters == null || !a.Parameters.TryGetValue(key, out var v)) return null;
            var s = v?.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
    }
}
