using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Artech.Architecture.Common.Objects;
using Artech.Common.Diagnostics;
using Artech.Genexus.Common.Parts;
using Artech.Genexus.Common.Parts.ExternalObject;
using Artech.Genexus.Common.Parts.SDT;
using GxBrain.Core.Validation;
using GxBrain.Nexus.Tools.Tools.Base;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;
using GxDomain = Artech.Genexus.Common.Objects.Domain;
using GxExternalObject = Artech.Genexus.Common.Objects.ExternalObject;
using GxGroup = Artech.Genexus.Common.Objects.Group;
using GxSdt = Artech.Genexus.Common.Objects.SDT;
using GxTransaction = Artech.Genexus.Common.Objects.Transaction;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>Lecturas de la revisión final sobre el SDK.</summary>
    internal sealed class SdkReviewHost : IReviewHost
    {
        private static readonly Regex ParmRx = new Regex(@"(?<![\w.&])parm\s*\(([^)]*)\)", RegexOptions.IgnoreCase);
        private readonly KnowledgeBase _kb;
        private readonly Dictionary<string, KBObject> _seen = new Dictionary<string, KBObject>();

        public SdkReviewHost(KnowledgeBase kb) => _kb = kb;

        private string Remember(KBObject o)
        {
            var key = o.Guid.ToString();
            _seen[key] = o;
            return key;
        }

        // Se vuelve a pedir al modelo: tras guardar o deshacer, la instancia vista puede ser vieja.
        private KBObject Get(string key)
            => _seen.TryGetValue(key, out var old) ? _kb.DesignModel.Objects.Get(old.Key) : null;

        public IList<string> FindKeys(ICollection<string> names)
            => names.SelectMany(n => KbLookup.ByName(_kb.DesignModel, n.Substring(n.LastIndexOf('.') + 1)))
                .Select(Remember).Distinct().ToList();

        public IList<string> Referencers(string key)
        {
            var obj = Get(key);
            if (obj == null) return new List<string>();
            return obj.GetReferencesTo().Select(r => _kb.DesignModel.Objects.Get(r.From))
                .Where(o => o != null && o.Guid != obj.Guid).Select(Remember).Distinct().ToList();
        }

        public ReviewObject Read(string key)
        {
            var obj = Get(key);
            if (obj == null) return null;
            var read = new ReviewObject { Type = obj.TypeDescriptor?.Name, Name = obj.Name, Members = Members(obj) };
            var rules = obj.Parts.Cast<KBObjectPart>().OfType<RulesPart>().FirstOrDefault();
            var parm = rules == null ? null : ParmRx.Match(GeneXusCodeSanitizer.Clean(rules.Source ?? ""));
            if (parm != null && parm.Success)
            {
                var variables = obj.Parts.Cast<KBObjectPart>().OfType<VariablesPart>().FirstOrDefault()?.Variables;
                read.Parm = string.Join(",", parm.Groups[1].Value.Split(',').Select(text =>
                {
                    var arg = text.Trim().ToLowerInvariant();
                    var name = arg.Substring(arg.LastIndexOf('&') + 1).Trim();
                    var v = variables?.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    return v == null ? arg : $"{arg}:{v.Type}({v.Length},{v.Decimals},{v.IsCollection})";
                }));
            }
            return read;
        }

        private static List<string> Members(KBObject obj)
        {
            var list = new List<string>();
            if (obj is GxTransaction trn)
                foreach (var level in trn.Structure.GetLevels())
                    list.AddRange(level.Attributes.Select(a => $"attr:{a.Attribute.Name}|{level.Name}"));
            else if (obj is GxAttribute att) list.Add($"type:{att.Type}({att.Length},{att.Decimals})");
            else if (obj is GxDomain domain) list.Add($"type:{domain.Type}({domain.Length},{domain.Decimals})");
            else if (obj is GxSdt sdt && sdt.SDTStructure?.Root is SDTLevel root) Items(root, "", list);
            else if (obj is GxExternalObject exo && exo.EXOStructure != null)
                list.AddRange(exo.EXOStructure.ExternalMethods.Cast<ExternalObjectMethod>().Select(m => "method:" + m.Name));
            else if (obj is GxGroup group)
                list.AddRange(group.GroupStructure.Members.Select(m => $"subtype:{m.Subtype?.Name}|{m.Supertype?.Name}"));
            return list;
        }

        private static void Items(SDTLevel level, string path, List<string> list)
        {
            foreach (var child in level.Items)
            {
                if (child is SDTItem item) list.Add($"item:{path}{item.Name}|{item.Type}|{item.IsCollection}");
                else if (child is SDTLevel sub)
                {
                    list.Add($"item:{path}{sub.Name}|{sub.IsCollection}");
                    Items(sub, path + sub.Name + ".", list);
                }
            }
        }

        // Validate llama a ValidateData de cada parte, esté o no cambiada (Save lo saltea si nada cambió).
        public IList<string> Errors(string key)
        {
            var obj = Get(key);
            if (obj == null) return new List<string>();
            var output = new OutputMessages();
            if (obj.Validate(output)) return new List<string>();
            var errors = output.OnlyErrors.Select(m => m.Text).ToList();
            if (errors.Count == 0) errors.Add(output.ErrorText);
            // Validate convierte sus excepciones en mensajes: no son errores del código.
            if (errors.Any(RejectionFormatter.LooksLikeException))
                throw new InvalidOperationException("Validate lanzó: " + string.Join(" | ", errors));
            return errors;
        }

        public string Code(string key)
            => string.Join("\n", Get(key)?.Parts.Cast<KBObjectPart>().OfType<SourcePart>().Select(p => p.Source)
                                 ?? Enumerable.Empty<string>());

        public IList<string> Variables(string key)
            => Get(key)?.Parts.Cast<KBObjectPart>().OfType<VariablesPart>().SelectMany(p => p.Variables)
                   .Select(v => v.Name).ToList() ?? new List<string>();
    }
}
