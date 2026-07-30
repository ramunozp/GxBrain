using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Artech.Architecture.Common.Descriptors;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Services;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using Artech.Genexus.Common.Parts.SDT;
using GxBrain.Cortex.Context;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;

namespace GxBrain.Nexus.Tools.Context
{
    /// <summary>
    /// Implementación de <see cref="IObjectContentReader"/>: lee los datos reales del objeto en foco
    /// (estructura de Transaction/BC con destino FK + parts Rules/Events/Variables/Source) desde la KB
    /// vía SDK. Reusa los mismos accesos que las tools de lectura (GetTransactionLevels/Attributes,
    /// GetRules/Events/Variables/Source). Devuelve null si no existe.
    /// </summary>
    public sealed class KbObjectContentReader : IObjectContentReader
    {
        private static readonly GxLogger Log = GxLogger.For<KbObjectContentReader>();

        public FocusObjectContent Read(string name, string type)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var model = UIServices.KB?.CurrentKB?.DesignModel;
            if (model == null) return null;

            var obj = FindObject(model, name, type);
            if (obj == null) return null;

            var resolvedType = obj.TypeDescriptor?.Name ?? obj.Type.ToString();
            var pkOwner = BuildPkOwnerMap(model);
            var levels = ReadLevels(obj, pkOwner);
            var parts = ReadParts(obj);
            return new FocusObjectContent(obj.Name, resolvedType, obj.Module?.Name, levels, parts);
        }

        // Estructura real de un SDT desde la KB (mismos accesos que get_sdt_structure). Texto compacto
        // para inyectar al contexto: el modelo escribe código con los items REALES, no inventados.
        // Recorre recursivamente SDTLevel anidados con indentación limpia (2 espacios por nivel).
        public string ReadSdtStructure(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var model = UIServices.KB?.CurrentKB?.DesignModel;
            if (model == null) return null;
            try
            {
                var sdt = FindObject(model, name, "SDT") as Artech.Genexus.Common.Objects.SDT;
                if (sdt == null) return null;

                var root = sdt.SDTStructure?.Root;
                if (root == null) return null;

                var sb = new StringBuilder();
                sb.AppendLine("SDT " + sdt.Name + ":");
                AppendLevel(root, sb, "  ");
                return sb.Length == 0 ? null : sb.ToString().TrimEnd();
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBrain] ReadSdtStructure '" + name + "': " + ex.Message);
                return null;
            }
        }

        private static void AppendLevel(SDTLevel level, StringBuilder sb, string indent)
        {
            foreach (var i in level.Items)
            {
                var sdtItem = i as SDTItem;
                if (sdtItem != null)
                {
                    var dom = sdtItem.DomainBasedOn?.Name;
                    var coll = sdtItem.IsCollection ? " [Collection]" : "";
                    var domTxt = string.IsNullOrEmpty(dom) ? "" : " (dominio " + dom + ")";
                    sb.AppendLine(indent + sdtItem.Name + ": " + sdtItem.Type + domTxt + coll);
                }
                else
                {
                    var subLevel = i as SDTLevel;
                    if (subLevel != null)
                    {
                        var coll = subLevel.IsCollection ? " [Collection of " + (subLevel.CollectionItemName ?? "Item") + "]" : "";
                        sb.AppendLine(indent + subLevel.Name + coll + ":");
                        AppendLevel(subLevel, sb, indent + "  ");
                    }
                }
            }
        }

        private static KBObject FindObject(KBModel model, string name, string type)
        {
            var all = model.Objects.GetAll();
            if (!string.IsNullOrWhiteSpace(type))
            {
                var td = KBObjectDescriptor.Get(type);
                if (td != null)
                {
                    var hit = all.FirstOrDefault(o =>
                        string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase) && o.Type == td.Id);
                    if (hit != null) return hit;
                }
            }
            // Sin match tipado: preferir el objeto no derivado (ej. Transaction) por sobre la
            // Table física homónima; la Table solo se devuelve si es el único match por nombre.
            KBObject fallback = null;
            foreach (var o in all)
            {
                if (!string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (!DerivedObjectTypes.IsDerived(o)) return o;
                if (fallback == null) fallback = o;
            }
            return fallback;
        }

        // ── Estructura (Transaction/BC) ───────────────────────────────────────
        private static List<FocusLevel> ReadLevels(KBObject obj, Dictionary<string, string> pkOwner)
        {
            var result = new List<FocusLevel>();
            var trn = obj as Artech.Genexus.Common.Objects.Transaction;
            if (trn == null) return result;

            try
            {
                foreach (var level in trn.Structure.GetLevels())
                {
                    var table = level.AssociatedTable;

                    // IsForeignKey por nombre (desde TransactionAttribute).
                    var fkByName = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    foreach (TransactionAttribute ta in level.Attributes)
                        fkByName[ta.Attribute.Name] = ta.IsForeignKey;

                    var attrs = new List<FocusAttribute>();
                    if (table != null)
                    {
                        foreach (var ta in table.TableStructure.Attributes)
                        {
                            var attr = ta.Attribute;
                            if (attr == null) continue;
                            fkByName.TryGetValue(attr.Name, out var isFk);
                            attrs.Add(new FocusAttribute(attr.Name, FormatType(attr), ta.IsKey, isFk,
                                FkTarget(isFk, attr.Name, pkOwner)));
                        }
                    }
                    else
                    {
                        foreach (TransactionAttribute ta in level.Attributes)
                            attrs.Add(new FocusAttribute(ta.Name, FormatType(ta.Attribute), ta.IsKey,
                                ta.IsForeignKey, FkTarget(ta.IsForeignKey, ta.Name, pkOwner)));
                    }

                    result.Add(new FocusLevel(level.Name, table?.Name, attrs, ReadIndexes(table)));
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] ReadLevels '" + obj.Name + "': " + ex.Message); }
            return result;
        }

        private static List<FocusIndex> ReadIndexes(Table table)
        {
            var result = new List<FocusIndex>();
            if (table == null) return result;
            try
            {
                foreach (TableIndex ti in table.TableIndexes.Indexes)
                {
                    var idx = ti.Index;
                    if (idx == null) continue;
                    var members = new List<string>();
                    var ms = idx.IndexStructure?.Members;
                    if (ms != null)
                        foreach (IndexMember m in ms)
                            members.Add(m.Attribute?.Name ?? m.Name);
                    result.Add(new FocusIndex(idx.Name, idx.IndexType.ToString(), members));
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] ReadIndexes '" + table.Name + "': " + ex.Message); }
            return result;
        }

        private static string FkTarget(bool isFk, string attrName, Dictionary<string, string> pkOwner)
            => (isFk && pkOwner.TryGetValue(attrName, out var t)) ? t : null;

        // Mapa atributo PK propio → transacción dueña. Un FK apunta a la transacción donde ese atributo
        // es PK (sirve tanto para la FK heredada de un nivel padre como para FK entre transacciones).
        private static Dictionary<string, string> BuildPkOwnerMap(KBModel model)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var obj in model.Objects.GetAll())
            {
                var trn = obj as Artech.Genexus.Common.Objects.Transaction;
                if (trn == null) continue;
                try
                {
                    var level0 = trn.Structure.GetLevels().FirstOrDefault();
                    if (level0 == null) continue;
                    foreach (TransactionAttribute ta in level0.Attributes)
                    {
                        if (!ta.IsKey || ta.IsForeignKey) continue;   // solo PK propia (no heredada)
                        var n = ta.Attribute?.Name;
                        if (!string.IsNullOrEmpty(n) && !map.ContainsKey(n)) map[n] = trn.Name;
                    }
                }
                catch (Exception ex) { Log.Warn("[GxBrain] BuildPkOwnerMap '" + obj.Name + "': " + ex.Message); }
            }
            return map;
        }

        private static string FormatType(GxAttribute attr)
        {
            if (attr == null) return "?";
            var t = attr.Type.ToString();
            int len = attr.Length;
            int dec = attr.Decimals;
            if (len > 0)
                return dec > 0 ? t + "(" + len + "." + dec + ")" : t + "(" + len + ")";
            return t;
        }

        // ── Parts (según el tipo) ─────────────────────────────────────────────
        private static List<FocusPart> ReadParts(KBObject obj)
        {
            var parts = new List<FocusPart>();

            var rules = SafePartSource<RulesPart>(obj, p => p.Source);
            if (!string.IsNullOrWhiteSpace(rules)) parts.Add(new FocusPart("Rules", rules));

            var events = SafePartSource<EventsPart>(obj, p => p.Source);
            if (!string.IsNullOrWhiteSpace(events)) parts.Add(new FocusPart("Events", events));

            var vars = ReadVariables(obj);
            if (!string.IsNullOrWhiteSpace(vars)) parts.Add(new FocusPart("Variables", vars));

            try
            {
                var source = GetSourcePartTool.GetSourceCode(obj);
                if (!string.IsNullOrWhiteSpace(source)) parts.Add(new FocusPart("Source", source));
            }
            catch (Exception ex) { Log.Warn("[GxBrain] ReadParts source '" + obj.Name + "': " + ex.Message); }

            return parts;
        }

        private static string SafePartSource<TPart>(KBObject obj, Func<TPart, string> getSource)
            where TPart : KBObjectPart
        {
            try
            {
                var part = obj.Parts.Get<TPart>();
                return part == null ? null : getSource(part);
            }
            catch (Exception ex) { Log.Warn("[GxBrain] Part " + typeof(TPart).Name + " '" + obj.Name + "': " + ex.Message); return null; }
        }

        private static string ReadVariables(KBObject obj)
        {
            try
            {
                var vp = obj.Parts.Get<VariablesPart>();
                if (vp == null) return null;
                var sb = new StringBuilder();
                foreach (var v in vp.Variables)
                {
                    var len = v.Length > 0 ? "(" + v.Length + ")" : "";
                    var basedOn = v.AttributeBasedOn?.Name;
                    var bo = string.IsNullOrEmpty(basedOn) ? "" : " (basado en " + basedOn + ")";
                    sb.AppendLine("  - &" + v.Name + ": " + v.Type + len + bo);
                }
                return sb.Length == 0 ? null : sb.ToString().TrimEnd();
            }
            catch (Exception ex) { Log.Warn("[GxBrain] ReadVariables '" + obj.Name + "': " + ex.Message); return null; }
        }
    }
}
