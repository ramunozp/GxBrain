using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using Artech.Udm.Framework;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>
    /// Lectura y escritura de los índices de una tabla. En el SDK (GX16 y GX18, verificado en
    /// Artech.Genexus.Common.dll) el índice pertenece a la part TableIndexes: al guardar la TABLA se guardan
    /// sus índices, se enlazan los nuevos y se borran los que ya no están en la colección. Guardar solo el
    /// Index deja un índice suelto que la tabla no conoce.
    /// </summary>
    internal static class TableIndexStore
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(TableIndexStore));

        public static List<Index> IndexesOf(Table table)
            => table.TableIndexes.Indexes.Select(ti => ti.Index).Where(i => i != null).ToList();

        public static Index Find(Table table, string name)
            => IndexesOf(table).FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Tabla que ya usa ese nombre de índice, o null. Un índice suelto (sin tabla) no cuenta:
        /// el SDK tampoco lo considera un conflicto (Index.ValidateUniqueName).</summary>
        public static Table OwnerOf(KBModel model, string indexName)
            => Index.GetAll(model)
                .Where(i => string.Equals(i.Name, indexName, StringComparison.OrdinalIgnoreCase))
                .Select(i => i.Table)
                .FirstOrDefault(t => t != null);

        /// <summary>Crea el índice de usuario, lo enlaza a la tabla y comprueba que quedó enlazado.</summary>
        public static Index Create(KBModel model, Table table, string name, bool isUnique, IEnumerable<GxAttribute> attributes)
        {
            var idx = Index.Create(model);
            idx.Name      = name;
            idx.IndexType = isUnique ? IndexType.Unique : IndexType.Duplicate;
            // Por defecto el SDK lo crea como Automatic, y GeneXus administra esos índices por su cuenta.
            idx.Source    = IndexSource.User;
            foreach (var attr in attributes)
                idx.IndexStructure.Members.Add(new IndexMember(idx.IndexStructure) { Attribute = attr, Order = IndexOrder.Ascending });

            try
            {
                table.TableIndexes.AddIndex(idx);
                table.Save();
                if (!IsLinked(model, table, idx))
                    throw new InvalidOperationException($"GeneXus guardó la tabla '{table.Name}' pero el índice '{name}' no quedó enlazado a ella.");
                var diff = SavedDiff(model, table, idx, isUnique, attributes);
                if (diff != null)
                    throw new InvalidOperationException(ReadBackDiff.FailMessage($"el índice '{name}'", diff, null));
                return idx;
            }
            catch (Exception ex)
            {
                Log.Error($"[TableIndex] No se pudo crear '{name}' en '{table.Name}'; se descarta.", ex);
                Discard(model, table, idx);
                throw;
            }
        }

        /// <summary>Quita el índice de la tabla y guarda la tabla: el SDK borra el índice que ya no está en ella.</summary>
        public static void Drop(KBModel model, Table table, Index idx)
        {
            var entry = table.TableIndexes.Indexes.First(ti => ti.Index != null && ti.Index.Guid == idx.Guid);
            var id = idx.Id;
            table.TableIndexes.Indexes.Remove(entry);
            try
            {
                table.Save();
            }
            catch (Exception ex)
            {
                Log.Error($"[TableIndex] No se pudo guardar '{table.Name}' al quitar '{idx.Name}'; se restaura en memoria.", ex);
                table.TableIndexes.Indexes.Add(entry);
                throw;
            }

            if (Table.Get(model, table.Id)?.TableIndexes.GetIndex(id) != null)
                throw new InvalidOperationException($"GeneXus guardó la tabla '{table.Name}' pero el índice '{idx.Name}' sigue en ella.");
            var leftover = Index.Get(model, id);
            if (leftover != null)
            {
                Log.Warn($"[TableIndex] '{idx.Name}' ya no está en '{table.Name}' pero seguía en la KB; se borra.");
                leftover.Delete();
            }
        }

        // Relee desde el modelo: la tabla lista el índice y la KB lo tiene como componente de esa tabla.
        private static bool IsLinked(KBModel model, Table table, Index idx)
        {
            if (Table.Get(model, table.Id)?.TableIndexes.GetIndex(idx.Id) == null) return false;
            var root = model.Objects.GetRootCompoundKey(idx.Key, ObjClass.Table);
            return !EntityKey.IsNullOrEmpty(root) && root.Id == table.Id;
        }

        // Tipo y miembros (en orden) del índice releído contra lo pedido.
        private static string SavedDiff(KBModel model, Table table, Index idx, bool isUnique, IEnumerable<GxAttribute> attributes)
        {
            var saved = Table.Get(model, table.Id)?.TableIndexes.GetIndex(idx.Id);
            if (saved == null) return "el índice no se puede releer";
            return new ReadBackDiff()
                .Add("tipo", isUnique ? IndexType.Unique : IndexType.Duplicate, saved.IndexType)
                .Add("atributos", string.Join(",", attributes.Select(a => a.Name)),
                    string.Join(",", saved.IndexStructure.Members.Select(m => m.Attribute?.Name)))
                .Result;
        }

        // Tras un fallo: que no quede ni en la tabla en memoria ni suelto en la KB.
        private static void Discard(KBModel model, Table table, Index idx)
        {
            try
            {
                var entry = table.TableIndexes.Indexes.FirstOrDefault(ti => ti.Index != null && ti.Index.Guid == idx.Guid);
                if (entry != null) table.TableIndexes.Indexes.Remove(entry);
                Index.Get(model, idx.Guid)?.Delete();
            }
            catch (Exception ex)
            {
                Log.Error($"[TableIndex] No se pudo descartar el índice '{idx.Name}' tras el fallo.", ex);
            }
        }
    }
}
