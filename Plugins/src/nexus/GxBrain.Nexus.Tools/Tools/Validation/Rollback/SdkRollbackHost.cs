using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Reflection;
using System.Threading;
using Artech.Architecture.Common.Events;
using Artech.Architecture.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>Implementación real sobre el SDK. Debe usarse entera en el hilo de la interfaz.</summary>
    public sealed class SdkRollbackHost : IRollbackHost, IReviewHost
    {
        private static readonly GxLogger Log = GxLogger.For<SdkRollbackHost>();
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly KnowledgeBase _kb;
        private readonly SessionContext _session;
        private readonly Func<SessionContext, IList<ToolCallEntry>, Func<string>, ExecuteResult> _execute;
        private KnowledgeBase.Transaction _transaction;
        private IDisposable _batch;
        private readonly SdkReviewHost _review;
        private bool _applied; // hubo transacción: el árbol puede tener nodos deshechos

        public SdkRollbackHost(KnowledgeBase kb, SessionContext session, Func<SessionContext, IList<ToolCallEntry>, Func<string>, ExecuteResult> execute)
        {
            _kb = kb;
            _session = session;
            _review = new SdkReviewHost(kb);
            _execute = execute;
        }

        private KBModel Model => _kb.DesignModel;

        public IList<string> FindKeys(ICollection<string> names) => _review.FindKeys(names);
        public ReviewObject Read(string key) => _review.Read(key);
        public IList<string> Referencers(string key) => _review.Referencers(key);
        public IList<string> Errors(string key) => _review.Errors(key);
        public string Code(string key) => _review.Code(key);
        public IList<string> Variables(string key) => _review.Variables(key);

        // El SDK no expone la cuenta: KnowledgeBase.UdmKB.Connection.m_Transactions.Current.
        public int Depth
        {
            get
            {
                try
                {
                    var udm = Udm();
                    var connection = udm.GetType().GetProperty("Connection", Any).GetValue(udm);
                    var storage = connection.GetType().GetField("m_Transactions", Any).GetValue(connection);
                    var current = (ICollection)storage.GetType().GetProperty("Current", Any).GetValue(storage);
                    // Si SQL Server la canceló, la lista sigue igual pero lo siguiente se confirmaría solo.
                    return current.Count > 0 && !IsAlive() ? 0 : current.Count;
                }
                catch (Exception ex)
                {
                    Log.Warn($"[probe_rollback] No se pudo contar las transacciones: {ex.Message}");
                    return -1;
                }
            }
        }

        // Ranura del hilo donde GeneXus guarda la transacción de SQL Server; cancelada = sin conexión.
        private static bool IsAlive()
            => Thread.GetData(Thread.GetNamedDataSlot("gxioSQL.DeklaritTransaction")) is IDbTransaction sql && sql.Connection != null;

        private object Udm() => typeof(KnowledgeBase).GetProperty("UdmKB", Any).GetValue(_kb);

        // El lote va por fuera de la transacción: el buscador, la especificación en segundo plano y la lista de
        // objetos recién trabajan cuando ya se deshizo todo.
        public void Begin()
        {
            _applied = true;
            _batch = BatchOperationManager.ScopedBatchOperation(Model);
            _transaction = _kb.BeginTransaction();
        }

        public void RollbackTo(int baseline)
        {
            var transaction = _transaction;
            _transaction = null;
            if (transaction == null) return;
            try { transaction.Rollback(); }
            finally
            {
                // Rollback deshace solo el nivel más interno: se vacía lo que haya quedado abierto.
                for (int i = 0; i < 20 && baseline >= 0 && Depth > baseline; i++)
                {
                    var udm = Udm();
                    udm.GetType().GetMethod("Rollback", Any, null, Type.EmptyTypes, null).Invoke(udm, null);
                }
                ((IDisposable)transaction).Dispose();
                // Con transacciones abiertas no habrá limpieza: el lote se cierra aquí.
                if (Depth != baseline)
                {
                    var batch = _batch;
                    _batch = null;
                    batch?.Dispose();
                }
            }
        }

        public ExecuteResult Execute(IList<ToolCallEntry> actions, Func<string> blockReason)
            => _execute(_session, actions, blockReason);

        public object Hold(IList<ToolCallEntry> actions)
        {
            HashSet<string> names = null;
            if (actions != null)
            {
                names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var action in actions)
                    if (action.Parameters != null)
                        foreach (var value in action.Parameters.Values) CaseNames.Collect(value, names);
            }
            return KbObjectsSnapshot.Select(Model, names);
        }

        public void Cleanup()
        {
            try
            {
                // Los modelos viven toda la sesión: sin recargarlos conservan generadores y data stores deshechos.
                _kb.ReloadModels();
                ((IKBModelObjectsCacheConfiguration)Model.Objects).ResetCaches();
                // Se llena por tipo+id y los ids se reutilizan: un SDT nuevo heredaría los datos del deshecho.
                Artech.Genexus.Common.Types.SDTLevelTypeInfo.SDTItemTypes.Clear();
                KbMemorySnapshot.ClearNormalizationCaches();
            }
            finally
            {
                var batch = _batch;
                _batch = null;
                batch?.Dispose();
                // Con el lote ya cerrado: nada vuelve a agregar nodos después de recargar.
                if (_applied) KbTreeCheck.Reload();
                _applied = false;
            }
        }

        public KbSnapshot Photo(PhotoKind kind, object held)
        {
            var snapshot = new KbSnapshot();
            var live = held as List<KBObject>;
            if (live != null)
            {
                KbObjectsSnapshot.Read(live, snapshot, KbObjectsSnapshot.LiveSection);
                KbObjectsSnapshot.Read(KbObjectsSnapshot.Select(Model, Names(kind, live)), snapshot, KbObjectsSnapshot.Section);
            }
            KbMemorySnapshot.Read(_kb, snapshot);
            KbTreeCheck.Read(Model, snapshot);
            if (kind != PhotoKind.World) ReadDatabase(snapshot, kind == PhotoKind.Quick);
            if (kind == PhotoKind.Full)
            {
                KbObjectsSnapshot.ReadTabs(Model, snapshot);
                KbFilesSnapshot.Read(_session.KbPath, snapshot);
            }
            return snapshot;
        }

        // Completa: todos los objetos actuales (así se ven los agregados). Si no, los del caso.
        private static ICollection<string> Names(PhotoKind kind, List<KBObject> live)
            => kind == PhotoKind.Full ? null
                : new HashSet<string>(live.Select(o => o.Name), StringComparer.OrdinalIgnoreCase);

        private string ReadText(string owner, string name)
        {
            var value = _kb.GetType().GetProperty(owner)?.GetValue(_kb);
            return value?.GetType().GetProperty(name)?.GetValue(value) as string;
        }

        private void ReadDatabase(KbSnapshot snapshot, bool quick)
        {
            try
            {
                // GX16 no tiene KBStorage: la cadena está en ConnectionInfo.
                var connection = ReadText("KBStorage", "ConnectionString");
                if (string.IsNullOrWhiteSpace(connection)) connection = ReadText("ConnectionInfo", "ConnectionStringFull");
                if (string.IsNullOrWhiteSpace(connection))
                    snapshot.Failures.Add("Base de datos: no se encontró la conexión de la KB.");
                else
                    KbDatabaseSnapshot.Read(connection, snapshot, quick);
            }
            catch (Exception ex)
            {
                Log.Warn($"[probe_rollback] No se pudo leer la base de la KB: {ex.Message}");
                snapshot.Failures.Add("Base de datos sin verificar: " + ex.Message);
            }
        }
    }
}
