using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Services;
using Artech.Genexus.Common.Services;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>Host real de la validación: la transacción y la limpieza son las de <see cref="SdkRollbackHost"/>.</summary>
    public sealed class SdkValidationHost : IValidationHost, IReviewHost
    {
        private static readonly GxLogger Log = GxLogger.For<SdkValidationHost>();
        private readonly KnowledgeBase _kb;
        private readonly SdkRollbackHost _inner;

        public SdkValidationHost(KnowledgeBase kb, SessionContext session,
            Func<SessionContext, IList<ToolCallEntry>, Func<string>, ExecuteResult> execute)
        {
            _kb = kb;
            _inner = new SdkRollbackHost(kb, session, execute);
        }

        public int Depth => _inner.Depth;
        public IList<string> FindKeys(ICollection<string> names) => _inner.FindKeys(names);
        public ReviewObject Read(string key) => _inner.Read(key);
        public IList<string> Referencers(string key) => _inner.Referencers(key);
        public IList<string> Errors(string key) => _inner.Errors(key);
        public string Code(string key) => _inner.Code(key);
        public IList<string> Variables(string key) => _inner.Variables(key);
        public void Begin() => _inner.Begin();
        public void RollbackTo(int baseline) => _inner.RollbackTo(baseline);
        public ExecuteResult Execute(IList<ToolCallEntry> actions, Func<string> blockReason) => _inner.Execute(actions, blockReason);
        public object Hold(IList<ToolCallEntry> actions) => _inner.Hold(actions);
        public KbSnapshot Photo(PhotoKind kind, object held) => _inner.Photo(kind, held);
        public void Cleanup() => _inner.Cleanup();

        public bool? IsSpecifying
        {
            get
            {
                try
                {
                    var service = GenexusBLServices.Specifier;
                    return service?.GetType().GetProperty("IsSpecifying")?.GetValue(service) as bool?;
                }
                catch (Exception ex)
                {
                    Log.Warn($"[validacion-deshacer] No se pudo saber si hay una especificación en curso: {ex.Message}");
                    return null;
                }
            }
        }

        // Si no se puede leer, lanza: sin saberlo no se empieza.
        public IList<string> UnsavedTabs(ICollection<string> names)
        {
            var manager = UIServices.IsDocumentManagerAvailable ? UIServices.DocumentManager : null;
            if (manager == null) throw new InvalidOperationException("DocumentManager no disponible.");
            return Named(names).Where(o => manager.IsOpenDocument(o, out var doc) && doc != null && doc.Dirty)
                .Select(o => o.Name).ToList();
        }

        public IDictionary<string, string> Stamps(ICollection<string> names)
        {
            var stamps = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var o in Named(names))
                stamps[$"{o.TypeDescriptor?.Name}:{o.Name} [{o.Guid}]"] = o.VersionId.ToString();
            return stamps;
        }

        private IEnumerable<KBObject> Named(ICollection<string> names)
            => names.SelectMany(n => KbLookup.ByName(_kb.DesignModel, n)).ToList();
    }
}
