using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.Mcp.Services
{
    /// <summary>
    /// Trackea objetos temporales por sesión (DryRun fuerte: crea `GxBTemp_X`, valida,
    /// revierte). No toca el SDK — solo registra qué hay vivo para descartarlo si algo falla.
    /// </summary>
    public class TempObjectManager : ITempObjectManager
    {
        private static readonly GxLogger Log = GxLogger.For<TempObjectManager>();

        private readonly object _lock = new object();
        private readonly Dictionary<string, HashSet<TempObjectEntry>> _tempObjects
            = new Dictionary<string, HashSet<TempObjectEntry>>(StringComparer.OrdinalIgnoreCase);

        // Mismo prefijo que DryRunEngine.TempPrefix — ver comentario ahí sobre por qué 7
        // caracteres (no 8) y su relación con BuildKbLimitsContextBlock en KbToolBase.cs.
        private static readonly string TempPrefix = "GxBTmp_";

        public static string MakeTempName(string objectName) => TempPrefix + objectName;

        public static bool IsTempName(string objectName) =>
            !string.IsNullOrEmpty(objectName) && objectName.StartsWith(TempPrefix, StringComparison.OrdinalIgnoreCase);

        public void RegisterTempObject(SessionContext session, string objectName, string objectType)
        {
            if (session == null || string.IsNullOrWhiteSpace(objectName)) return;
            lock (_lock)
            {
                var key = session.SessionId ?? "global";
                if (!_tempObjects.TryGetValue(key, out var set))
                {
                    set = new HashSet<TempObjectEntry>();
                    _tempObjects[key] = set;
                }
                set.Add(new TempObjectEntry(MakeTempName(objectName), objectName, objectType));
                Log.Info($"[TempObjectManager] Registrado temporal: '{objectType}:{MakeTempName(objectName)}' (original: '{objectName}'). Sesión={session.SessionId}");
            }
        }

        public bool IsTempObject(SessionContext session, string objectName, string objectType)
        {
            if (session == null || string.IsNullOrWhiteSpace(objectName)) return false;
            lock (_lock)
            {
                var key = session.SessionId ?? "global";
                if (_tempObjects.TryGetValue(key, out var set))
                {
                    return set.Contains(new TempObjectEntry(objectName, objectName, objectType));
                }
                return false;
            }
        }

        public void CommitTempObject(SessionContext session, string objectName, string objectType)
        {
            if (session == null || string.IsNullOrWhiteSpace(objectName)) return;
            lock (_lock)
            {
                var key = session.SessionId ?? "global";
                if (_tempObjects.TryGetValue(key, out var set))
                {
                    var entry = new TempObjectEntry(objectName, objectName, objectType);
                    if (set.Remove(entry))
                        Log.Info($"[TempObjectManager] Committed (promovido a real): '{objectType}:{objectName}'. Sesión={session.SessionId}");
                }
            }
        }

        public void DiscardTempObject(SessionContext session, string objectName, string objectType)
        {
            if (session == null || string.IsNullOrWhiteSpace(objectName)) return;
            lock (_lock)
            {
                var key = session.SessionId ?? "global";
                if (_tempObjects.TryGetValue(key, out var set))
                {
                    var entry = new TempObjectEntry(objectName, objectName, objectType);
                    if (set.Remove(entry))
                        Log.Info($"[TempObjectManager] Descartado temporal: '{objectType}:{objectName}'. Sesión={session.SessionId}");
                }
            }
        }

        public void DiscardAllTempObjects(SessionContext session)
        {
            if (session == null) return;
            lock (_lock)
            {
                var key = session.SessionId ?? "global";
                if (_tempObjects.TryGetValue(key, out var set))
                {
                    foreach (var e in set)
                        Log.Info($"[TempObjectManager] Descartando temporal residual: '{e.ObjectType}:{e.ObjectName}'. Sesión={session.SessionId}");
                    set.Clear();
                }
            }
        }

        public IReadOnlyList<(string objectName, string objectType)> GetTempObjects(SessionContext session)
        {
            if (session == null) return Array.Empty<(string, string)>();
            lock (_lock)
            {
                var key = session.SessionId ?? "global";
                if (_tempObjects.TryGetValue(key, out var set))
                    return set.Select(e => (e.ObjectName, e.ObjectType)).ToList();
                return Array.Empty<(string, string)>();
            }
        }

        private class TempObjectEntry
        {
            public string ObjectName { get; }
            public string OriginalName { get; }
            public string ObjectType { get; }

            public TempObjectEntry(string objectName, string originalName, string objectType)
            {
                ObjectName = objectName;
                OriginalName = originalName;
                ObjectType = objectType;
            }

            public override bool Equals(object obj)
            {
                if (obj is TempObjectEntry other)
                {
                    return string.Equals(ObjectName, other.ObjectName, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(ObjectType, other.ObjectType, StringComparison.OrdinalIgnoreCase);
                }
                return false;
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = 17;
                    if (ObjectName != null) hash = hash * 31 + ObjectName.ToUpperInvariant().GetHashCode();
                    if (ObjectType != null) hash = hash * 31 + ObjectType.ToUpperInvariant().GetHashCode();
                    return hash;
                }
            }
        }
    }
}
