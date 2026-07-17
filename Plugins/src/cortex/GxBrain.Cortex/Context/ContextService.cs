using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Localization;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Orquesta el contexto de la KB. Dos usos:
    /// (1) <see cref="Build"/>/<see cref="Refresh"/>: genera/refresca los archivos del contexto.
    /// (2) <see cref="BuildPromptContext"/>: arma, por cada prompt, el contexto que se enviaría al LLM
    ///     (detecta el objeto + ensambla ley + manifest + objeto en foco).
    /// </summary>
    public class ContextService
    {
        private readonly IKbReader _reader;
        private readonly ContextStore _store;
        private readonly IContextProgress _progress;
        private readonly IObjectContentReader _contentReader;
        private readonly KnowledgeLoader _knowledge;

        private ContextBuildResult _last;

        public ContextService(IKbReader reader, ContextStore store, IContextProgress progress = null,
            IObjectContentReader contentReader = null, string knowledgePath = null, string customKnowledgePath = null)
        {
            _reader = reader;
            _store = store;
            _progress = progress;
            _contentReader = contentReader;
            _knowledge = string.IsNullOrEmpty(knowledgePath) ? null : new KnowledgeLoader(knowledgePath, customKnowledgePath);
        }

        private void Report(string phase, string detail, bool done = false)
            => _progress?.Report(new ContextProgressEvent(phase, detail, done));

        /// <summary>
        /// Relaciones de 1er nivel de un objeto (hijos/padres) desde el grafo ya construido en memoria
        /// por <see cref="Build"/>. No vuelve a leer la KB. Null si todavía no se corrió Build() o el
        /// objeto no tiene relaciones registradas.
        /// </summary>
        public KbRelationsSnapshot GetRelations(string objectName)
        {
            if (_last?.Relations == null || string.IsNullOrWhiteSpace(objectName)) return null;
            var children = _last.Relations.ChildrenOf(objectName);
            var parents = _last.Relations.ParentsOf(objectName);
            if (children.Count == 0 && parents.Count == 0) return null;
            return new KbRelationsSnapshot(children, parents);
        }

        /// <summary>Nombres del inventario vivo de la KB (requiere haber corrido <see cref="Build"/> antes).</summary>
        public IReadOnlyCollection<string> GetKnownObjectNames()
        {
            if (_last?.Inventory == null) return System.Array.Empty<string>();
            return _last.Inventory
                .Select(i => i.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();
        }

        /// <summary>Build inicial: arma todo, persiste los 4 archivos y reporta progreso.</summary>
        public ContextBuildResult Build(string language = "es")
        {
            Report("start", Msg.BuildingContext(language));
            var objects = _reader.ReadAll();

            Report("manifest", Msg.BuildingManifest(language));
            var manifest = ManifestBuilder.Build(objects);

            Report("inventory", Msg.BuildingInventory(language));
            var inventory = InventoryBuilder.Build(objects);

            Report("relations", Msg.BuildingRelations(language));
            var relations = RelationGraph.Build(objects);

            var entries = SnapshotBuilder.Build(objects);

            // Persistir los 4 artefactos del contexto.
            _store.SaveManifest(manifest);
            _store.SaveInventory(inventory);
            _store.SaveRelations(relations.ToData());
            _store.SaveSnapshot(entries);

            _last = new ContextBuildResult(entries, inventory, manifest, relations);
            Report("done", Msg.ContextBuilt(language), done: true);
            return _last;
        }

        /// <summary>
        /// Refresh por tiempo: compara el snapshot guardado contra el nuevo, persiste el nuevo y
        /// devuelve el diff (agregados/eliminados/modificados).
        /// </summary>
        public ContextDiffResult Refresh(string language = "es")
        {
            Report("start", Msg.RefreshingContext(language));
            var previous = _store.LoadSnapshot();
            var objects = _reader.ReadAll();
            var current = SnapshotBuilder.Build(objects);

            var diff = ContextDiff.Compare(previous, current);
            _store.SaveSnapshot(current);

            Report("done", Msg.ContextRefreshed(language), done: true);
            return diff;
        }

        /// <summary>
        /// Arma el <see cref="ContextEnvelope"/> que se enviaría al LLM para un prompt: detecta el
        /// objeto contra el inventario, arma la ley (con las tools del registry), agrega manifest y
        /// el contenido real del objeto en foco (estructura + parts + padre/hijo). Si no hay content
        /// reader o el objeto no aporta contenido, usa la lista plana de referencias como respaldo.
        /// Requiere haber corrido <see cref="Build"/> antes.
        /// </summary>
        public ContextEnvelope BuildPromptContext(string prompt, string tone,
            IReadOnlyList<string> readTools, IReadOnlyList<string> writeTools,
            bool jsonActions = true, string recentHistory = null, int messageCount = 0,
            IReadOnlyDictionary<string, string> phaseObjectTypes = null, string language = "es")
        {
            var r = _last;
            string detected = null;
            string detectedType = null;
            string objectContent = null;
            string manifestSummary = null;

            if (r != null)
            {
                detected = ObjectDetector.Detect(prompt, r.Inventory.Select(i => i.Name).ToList());
                manifestSummary = SummarizeManifest(r.Manifest);

                if (detected != null && r.Relations != null)
                {
                    var children = r.Relations.ChildrenOf(detected);
                    var parents = r.Relations.ParentsOf(detected);

                    var invItem = r.Inventory
                        .FirstOrDefault(i => string.Equals(i.Name, detected, System.StringComparison.OrdinalIgnoreCase));
                    detectedType = invItem?.Type;

                    FocusObjectContent content = null;
                    if (_contentReader != null && detectedType != null)
                    {
                        content = _contentReader.Read(detected, detectedType);
                    }

                    objectContent = content != null
                        ? FocusContentFormatter.Format(content, children, parents)
                        : "Objeto en foco: " + detected + "\n" +
                          "Llama a (sale, 1er nivel): " + string.Join(", ", children) + "\n" +
                          "Lo llama (entra, 1er nivel): " + string.Join(", ", parents);
                }
            }

            var systemPrompt = SystemPromptBuilder.Build(new SystemPromptOptions
            {
                Tone = tone ?? "",
                ReadTools = readTools ?? new List<string>(),
                WriteTools = writeTools ?? new List<string>(),
                ReadToolCount = readTools?.Count ?? 0,
                WriteToolCount = writeTools?.Count ?? 0,
                JsonActions = jsonActions,
                MessageCount = messageCount,
                Language = language
            });

            return EnvelopeBuilder.Build(detected, new ContextAssemblyInput
            {
                SystemPrompt = systemPrompt,
                KbManifestSummary = manifestSummary,
                UniversalRag = _knowledge?.GetUniversalRag(),
                UniversalSkill = _knowledge?.GetUniversalSkills(),
                Rag = detectedType != null ? _knowledge?.GetTypeRag(detectedType) : null,
                TypeSkill = detectedType != null ? _knowledge?.GetTypeSkill(detectedType) : null,
                MentionedRag = _knowledge?.GetMentionedRag(prompt, detectedType),
                PhaseObjectsRag = BuildPhaseObjectsRag(phaseObjectTypes, detectedType),
                SdtDefinitions = BuildSdtDefinitions(prompt, detected, r),
                LearnedErrors = LearnedErrorsStore.LoadForContext(),
                ObjectContent = objectContent,
                History = string.IsNullOrWhiteSpace(recentHistory) ? null : recentHistory
            });
        }

        // RAG de los tipos declarados por la fase activa (PhaseDefinition.ObjectTypes) que no sea el tipo
        // ya cargado como "detectedType". Cubre objetos NUEVOS que la fase va a crear: no están en el
        // inventario de la KB, así que ObjectDetector nunca los va a encontrar ni va a poder inferir su
        // tipo — acá el tipo viene declarado explícitamente, no detectado.
        private string BuildPhaseObjectsRag(IReadOnlyDictionary<string, string> phaseObjectTypes, string detectedType)
        {
            if (_knowledge == null || phaseObjectTypes == null || phaseObjectTypes.Count == 0) return null;

            var types = phaseObjectTypes.Values
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Where(t => !string.Equals(t, detectedType, System.StringComparison.OrdinalIgnoreCase))
                .Distinct(System.StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (types.Count == 0) return null;

            var sb = new System.Text.StringBuilder();
            foreach (var type in types)
            {
                var rag = _knowledge.GetTypeRag(type);
                if (string.IsNullOrEmpty(rag)) continue;
                sb.AppendLine($"### {type}");
                sb.AppendLine(rag);
                sb.AppendLine();
            }
            return sb.Length == 0 ? null : sb.ToString().TrimEnd();
        }

        // Parte B: detecta SDT de la KB nombrados en el prompt (distintos del objeto en foco) y lee su
        // estructura REAL. Así el modelo escribe código con los items reales del SDT, no inventados.
        private string BuildSdtDefinitions(string prompt, string focusObject, ContextBuildResult r)
        {
            if (_contentReader == null || r?.Inventory == null || string.IsNullOrWhiteSpace(prompt)) return null;
            var lower = prompt.ToLowerInvariant();

            var sdtNames = r.Inventory
                .Where(i => string.Equals(i.Type, "SDT", System.StringComparison.OrdinalIgnoreCase))
                .Select(i => i.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n)
                            && !string.Equals(n, focusObject, System.StringComparison.OrdinalIgnoreCase)
                            && lower.Contains(n.ToLowerInvariant()))
                .Distinct(System.StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .ToList();
            if (sdtNames.Count == 0) return null;

            var sb = new System.Text.StringBuilder();
            foreach (var n in sdtNames)
            {
                string s = null;
                try { s = _contentReader.ReadSdtStructure(n); }
                catch { /* lectura best-effort */ }
                if (!string.IsNullOrEmpty(s)) { sb.AppendLine(s); sb.AppendLine(); }
            }
            return sb.Length == 0 ? null : sb.ToString().TrimEnd();
        }

        private static string SummarizeManifest(KbManifest m)
        {
            if (m == null) return null;
            var types = string.Join(", ", m.CountByType
                .OrderByDescending(k => k.Value)
                .Take(8)
                .Select(k => k.Key + ": " + k.Value));
            return "Total objetos: " + m.TotalObjects + ". Por tipo: " + types + ".";
        }
    }
}
