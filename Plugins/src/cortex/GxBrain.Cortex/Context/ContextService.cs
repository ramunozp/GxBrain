using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GxBrain.Core.Localization;
using GxBrain.Core.Models;
using GxBrain.Logging;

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
        private readonly IPatternInfoReader _patternReader;
        private static readonly GxLogger Log = GxLogger.For<ContextService>();
        // Tope global (chars) del bloque RAG+skills por prompt — ver KnowledgeBudget.
        internal const int MaxKnowledgeChars = 60000;

        private readonly KnowledgeLoader _knowledge;

        /// <summary>
        /// Devuelve la línea de plataforma de la KB (ver PanelTypeResolver.Describe) para el system prompt.
        /// Lo fija Nexus al crear el servicio; null = sin línea de plataforma.
        /// </summary>
        public Func<string> PlatformDescriber { get; set; }

        private ContextBuildResult _last;
        private readonly object _refreshLock = new object();
        private DateTime _lastRefreshUtc = DateTime.MinValue;

        public ContextService(IKbReader reader, ContextStore store, IContextProgress progress = null,
            IObjectContentReader contentReader = null, string knowledgePath = null, string customKnowledgePath = null,
            IPatternInfoReader patternReader = null)
        {
            _reader = reader;
            _store = store;
            _progress = progress;
            _contentReader = contentReader;
            _patternReader = patternReader;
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

        // Construcción en memoria de manifest/inventory/relations/entries a partir de objetos ya
        // leídos de la KB. No persiste ni asigna _last: eso queda a cargo de quien llama.
        private static ContextBuildResult BuildResultFrom(IReadOnlyList<KbObjectInfo> objects)
        {
            var manifest = ManifestBuilder.Build(objects);
            var inventory = InventoryBuilder.Build(objects);
            var relations = RelationGraph.Build(objects);
            var entries = SnapshotBuilder.Build(objects);
            return new ContextBuildResult(entries, inventory, manifest, relations);
        }

        /// <summary>Build inicial: arma todo, persiste los 4 archivos y reporta progreso.</summary>
        public ContextBuildResult Build(string language = "es")
        {
            Report("start", Msg.BuildingContext(language));
            var objects = _reader.ReadAll();

            Report("manifest", Msg.BuildingManifest(language));
            Report("inventory", Msg.BuildingInventory(language));
            Report("relations", Msg.BuildingRelations(language));
            var result = BuildResultFrom(objects);

            // Persistir los 4 artefactos del contexto.
            _store.SaveManifest(result.Manifest);
            _store.SaveInventory(result.Inventory);
            _store.SaveRelations(result.Relations.ToData());
            _store.SaveSnapshot(result.Entries);

            _last = result;
            _lastRefreshUtc = DateTime.UtcNow;
            Report("done", Msg.ContextBuilt(language), done: true);
            return _last;
        }

        /// <summary>
        /// Refresh por tiempo o a pedido: relee la KB completa, reconstruye y reasigna
        /// <c>_last</c> (para que <see cref="BuildPromptContext"/> deje de detectar contra un
        /// inventario congelado), persiste los 4 artefactos y devuelve el diff del snapshot
        /// (agregados/eliminados/modificados) contra la versión anterior. Serializado con
        /// <see cref="_refreshLock"/>: si ya hay un Refresh en curso, retorna un diff vacío sin
        /// releer ni reescribir, en vez de bloquear al llamador.
        /// </summary>
        public ContextDiffResult Refresh(string language = "es")
        {
            if (!Monitor.TryEnter(_refreshLock))
                return new ContextDiffResult(new List<KbContextEntry>(), new List<KbContextEntry>(), new List<KbContextEntry>());
            try
            {
                Report("start", Msg.RefreshingContext(language));
                var previous = _store.LoadSnapshot();
                var objects = _reader.ReadAll();
                var result = BuildResultFrom(objects);

                var diff = ContextDiff.Compare(previous, result.Entries);

                _store.SaveManifest(result.Manifest);
                _store.SaveInventory(result.Inventory);
                _store.SaveRelations(result.Relations.ToData());
                _store.SaveSnapshot(result.Entries);

                _last = result;
                _lastRefreshUtc = DateTime.UtcNow;

                Report("done", Msg.ContextRefreshed(language), done: true);
                return diff;
            }
            finally
            {
                Monitor.Exit(_refreshLock);
            }
        }

        /// <summary>
        /// Refresca el contexto antes de un prompt iniciado por el usuario (chat/fases/terminal),
        /// con un throttle corto para no releer dos veces dentro del mismo mensaje. Best-effort:
        /// devuelve null si el throttle lo saltea; el caller no debe frenar el prompt por esto.
        /// </summary>
        public ContextDiffResult EnsureFresh(string language = "es", int throttleSeconds = 5)
        {
            if ((DateTime.UtcNow - _lastRefreshUtc).TotalSeconds < throttleSeconds) return null;
            return Refresh(language);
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
            IReadOnlyDictionary<string, string> phaseObjectTypes = null, string language = "es",
            RequestCategory? requestCategory = null, bool isAgent = false,
            IReadOnlyList<string> agentObjectTypes = null, bool followUserLanguage = false)
        {
            // Poda de contexto por categoría de intención (default null = sin poda, comportamiento
            // de siempre) — ver CURRENT_TASK_SPEC.md sección 2 para la matriz completa y su
            // justificación (caso real: 86.7KB de contexto para comentar un Procedure de 109 líneas).
            var pruneMentionedRag = requestCategory == RequestCategory.Comment
                || requestCategory == RequestCategory.Query
                || requestCategory == RequestCategory.ErrorDiagnosis
                || requestCategory == RequestCategory.Modify;
            var pruneRelations = requestCategory == RequestCategory.Comment
                || requestCategory == RequestCategory.Query
                || requestCategory == RequestCategory.ErrorDiagnosis;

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
                    var children = pruneRelations ? new List<string>() : r.Relations.ChildrenOf(detected);
                    var parents  = pruneRelations ? new List<string>() : r.Relations.ParentsOf(detected);

                    var invItem = r.Inventory
                        .FirstOrDefault(i => string.Equals(i.Name, detected, System.StringComparison.OrdinalIgnoreCase));
                    detectedType = invItem?.Type;

                    FocusObjectContent content = null;
                    bool readerConsultado = false;
                    if (_contentReader != null && detectedType != null)
                    {
                        content = _contentReader.Read(detected, detectedType);
                        readerConsultado = true;
                    }

                    if (content != null)
                    {
                        objectContent = FocusContentFormatter.Format(content, children, parents);
                    }
                    else if (readerConsultado)
                    {
                        // El lector fue consultado y no devolvió contenido para el objeto detectado
                        // (ausente por borrado/restore, o no verificable). No afirmar el foco: se
                        // descarta también la detección para no arrastrar RAG por tipo de un objeto
                        // que no se pudo confirmar contra la KB viva.
                        objectContent = null;
                        detected = null;
                        detectedType = null;
                    }
                    else
                    {
                        objectContent = "Objeto en foco: " + detected + "\n" +
                            "Llama a (sale, 1er nivel): " + string.Join(", ", children) + "\n" +
                            "Lo llama (entra, 1er nivel): " + string.Join(", ", parents);
                    }
                }
            }

            var patternContext = BuildPatternContext(detected, detectedType);

            var systemPrompt = SystemPromptBuilder.Build(new SystemPromptOptions
            {
                Tone = tone ?? "",
                ReadTools = readTools ?? new List<string>(),
                WriteTools = writeTools ?? new List<string>(),
                ReadToolCount = readTools?.Count ?? 0,
                WriteToolCount = writeTools?.Count ?? 0,
                JsonActions = jsonActions,
                MessageCount = messageCount,
                Language = language,
                FollowUserLanguage = followUserLanguage,
                IsAgent = isAgent,
                PlatformLine = PlatformDescriber?.Invoke()
            });

            var assemblyInput = new ContextAssemblyInput
            {
                SystemPrompt = systemPrompt,
                KbManifestSummary = manifestSummary,
                UniversalRag = _knowledge?.GetUniversalRag(prompt),
                UniversalSkill = _knowledge?.GetUniversalSkills(prompt),
                Rag = detectedType != null ? _knowledge?.GetTypeRag(detectedType) : null,
                TypeSkill = detectedType != null ? _knowledge?.GetTypeSkill(detectedType) : null,
                MentionedRag = pruneMentionedRag ? null : _knowledge?.GetMentionedRag(prompt, detectedType),
                MentionedSkill = pruneMentionedRag ? null : _knowledge?.GetMentionedSkills(prompt, detectedType),
                PhaseObjectsRag = BuildPhaseObjectsRag(phaseObjectTypes, detectedType),
                SdtDefinitions = NeedsSdtContext(agentObjectTypes, detectedType)
                    ? BuildSdtDefinitions(prompt, detected, r) : null,
                LearnedErrors = LearnedErrorsStore.LoadForContext(objectType: detectedType),
                ObjectContent = objectContent,
                PatternContext = patternContext,
                History = string.IsNullOrWhiteSpace(recentHistory) ? null : recentHistory
            };
            KnowledgeBudget.Apply(assemblyInput, MaxKnowledgeChars, prompt?.ToLowerInvariant());
            return EnvelopeBuilder.Build(detected, assemblyInput);
        }

        // Bloque de patrón SOLO para el objeto en foco (nunca en lote). Best-effort: sin patrón o ante
        // cualquier fallo del SDK de patrones devuelve null (con log) y el contexto se arma igual.
        private string BuildPatternContext(string detected, string detectedType)
        {
            if (_patternReader == null || detected == null) return null;
            try
            {
                var info = _patternReader.Read(detected, detectedType);
                if (info == null) return null;
                var block = PatternContextFormatter.Format(detected, info);
                if (string.IsNullOrEmpty(block)) return null;
                Log.Info($"[Patterns][Contexto] '{detected}': bloque {(info.IsGenerated ? "generado" : "padre")} " +
                         $"agregado ({block.Length} chars, patrón={info.Pattern}, instancia={info.InstanceName}).");
                return block;
            }
            catch (Exception ex)
            {
                Log.Warn($"[Patterns][Contexto] '{detected}': no se pudo leer el patrón, se omite el bloque: {ex.Message}");
                return null;
            }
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

        private static bool NeedsSdtContext(IReadOnlyList<string> agentObjectTypes, string detectedType)
        {
            if (agentObjectTypes == null || agentObjectTypes.Count == 0) return true;
            return agentObjectTypes.Any(t => string.Equals(t, "SDT", StringComparison.OrdinalIgnoreCase))
                || string.Equals(detectedType, "SDT", StringComparison.OrdinalIgnoreCase);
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
                catch (Exception ex) { Log.Warn($"[Context] No se pudo leer la estructura del SDT '{n}': {ex.Message}"); }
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
