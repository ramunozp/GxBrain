using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using GxBrain.Logging;

namespace GxBrain.Cortex.Context
{
    public interface IKnowledgeLoader
    {
        // 'prompt' opcional (2026-07-29): si se pasa, el par universal (rag+skill) solo se incluye
        // cuando alguna de sus palabras clave aparece en el prompt — ver UniversalPairs. Si se omite
        // (null), se mantiene el comportamiento histórico: TODO el contenido universal, sin filtrar
        // (lo sigue necesitando Sentinel — ver BuildKnowledgeBlock — y los tests existentes).
        string GetUniversalRag(string prompt = null);
        string GetUniversalSkills(string prompt = null);
        string GetTypeRag(string objectType);
        string GetTypeSkill(string objectType);
        string GetMentionedRag(string prompt, string excludeType);
        IReadOnlyList<string> GetAvailableTypes();
        bool HasKnowledge { get; }
    }

    public sealed class KnowledgeLoader : IKnowledgeLoader
    {
        private static readonly GxLogger Log = GxLogger.For<KnowledgeLoader>();

        private readonly string _knowledgePath;
        private readonly Dictionary<string, (string rag, string skill)> _typeMap = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

        // Contenido custom del usuario SOLAMENTE (ver LoadCustomKnowledge) — siempre incluido, sin
        // filtrar. El contenido de los UniversalPairs de abajo vive aparte (_universalPairContent),
        // porque ese sí se filtra por palabras clave cuando el llamador pasa un prompt.
        private string _universalRag;
        private string _universalSkill;

        // Contenido de cada par universal (variables, buenas prácticas) + sus palabras clave, cargado
        // una vez. Separado de _universalRag/_universalSkill para poder filtrar por mención (ver
        // GetUniversalRag/GetUniversalSkills) sin perder el comportamiento histórico "siempre todo".
        private readonly List<(string rag, string skill, string[] keywords)> _universalPairContent =
            new List<(string, string, string[])>();

        // Conocimiento custom del usuario: {environment activo}/web/GxBrain/rag|skill/<tipo>_<contexto>.md.
        // Se SUMA al rag/skill base del tipo (nunca lo reemplaza). Si el prefijo de tipo no matchea
        // ningún tipo conocido, el archivo entero se trata como universal (se suma a _universalRag/_universalSkill).
        private readonly Dictionary<string, string> _customTypeRag = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _customTypeSkill = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Catálogo (knowledge_catalog.json): entries con keywords → usado para traer RAG por MENCIÓN,
        // no solo por el tipo del objeto en foco. Rescata docs que no están mapeados a un tipo (ej. Messages).
        private sealed class CatalogEntry
        {
            public string Folder;
            public string File;
            public int Priority;
            public List<string> Keywords = new List<string>();
        }
        private readonly List<CatalogEntry> _catalog = new List<CatalogEntry>();

        public bool HasKnowledge => !string.IsNullOrEmpty(_knowledgePath) && Directory.Exists(_knowledgePath);

        // Palabras clave por par (2026-07-29): mismo criterio que el catálogo de RAG por mención
        // (ver GetMentionedRag) — si ninguna aparece en el prompt, ese par universal no se manda.
        private static readonly (string rag, string skill, string[] keywords)[] UniversalPairs = new[]
        {
            ("genexus-variable-rag.md", "genexus-variable.md",
                new[] { "variable", "&", "dominio", "domain", "based on", "basado en" }),
            ("genexus-best-practices-rag.md", "genexus-best-practices.md",
                new[] { "buena practica", "buenas practicas", "best practice", "convencion", "estandar",
                        "performance", "rendimiento", "seguridad", "naming", "nombrado", "recomendacion",
                        "antipatron", "optimizacion", "calidad" })
        };

        private static readonly (string type, string rag, string skill)[] TypePairs = new[]
        {
            ("Transaction", "genexus-transaction-rag.md", "genexus-transaction.md"),
            ("Procedure", "genexus-procedure-rag.md", "genexus-procedure.md"),
            ("WebPanel", "genexus-webpanel-rag.md", "genexus-webpanel.md"),
            ("Panel", "genexus-panel-rag.md", "genexus-panel.md"),
            ("SDT", "genexus-sdt-rag.md", "genexus-sdt.md"),
            ("BC", "genexus-bc-rag.md", "genexus-bc.md"),
            ("DataProvider", "genexus-dataprovider-rag.md", "genexus-dataprovider.md"),
            ("DataSelector", "genexus-dataselector-rag.md", "genexus-dataselector.md"),
            ("WebComponent", "genexus-webcomponent-rag.md", "genexus-webcomponent.md"),
            ("Query", "genexus-query-rag.md", "genexus-query.md"),
            ("Report", "genexus-report-rag.md", "genexus-report.md"),
            ("Domain", "genexus-domain-rag.md", "genexus-domain.md"),
            ("Table", "genexus-table-rag.md", "genexus-table.md"),
            ("Module", "genexus-modules-folders-rag.md", "genexus-module.md"),
            ("Menu", "genexus-menu-rag.md", "genexus-menu.md"),
            ("MasterPage", "genexus-masterpage-rag.md", "genexus-masterpage.md"),
            ("Theme", "genexus-theme-rag.md", "genexus-theme.md"),
            ("Image", "genexus-image-rag.md", "genexus-image.md"),
            ("Document", "genexus-document-rag.md", "genexus-document.md"),
            ("Dashboard", "genexus-dashboard-rag.md", "genexus-dashboard.md"),
            ("BPD", "genexus-bpd-rag.md", "genexus-bpd.md"),
            ("DataView", "genexus-dataview-rag.md", "genexus-dataview.md"),
            ("ExternalObject", "genexus-externalobject-rag.md", "genexus-externalobject.md"),
            ("SubTypeGroup", "genexus-subtypegroup-rag.md", "genexus-subtypegroup.md"),
            ("DeploymentUnit", "genexus-deploymentunit-rag.md", "genexus-deploymentunit.md"),
            ("Language", "genexus-language-rag.md", "genexus-language.md"),
            ("Agent", "genexus-agent-rag.md", "genexus-agent.md"),
            ("File", "genexus-file-rag.md", "genexus-file.md"),
            ("Stencil", "genexus-stencil-rag.md", "genexus-stencil.md"),
            ("UserControl", "genexus-usercontrol-rag.md", "genexus-usercontrol.md"),
            ("DSO", "genexus-dso-rag.md", "genexus-dso.md"),
            ("URLRewrite", "genexus-rewriter-rag.md", "genexus-rewriter.md"),
            ("APIObject", "genexus-apiobject-rag.md", "genexus-apiobject.md"),
        };

        private readonly string _customPath;

        public KnowledgeLoader(string knowledgePath, string customPath = null)
        {
            _knowledgePath = knowledgePath;
            _customPath = customPath;

            if (!HasKnowledge)
            {
                _universalRag = null;
                _universalSkill = null;
                return;
            }

            foreach (var pair in UniversalPairs)
            {
                var ragContent = ReadFile("rag", pair.rag);
                var skillContent = ReadFile("skill", pair.skill);
                _universalPairContent.Add((ragContent, skillContent, pair.keywords));
            }

            foreach (var pair in TypePairs)
            {
                _typeMap[pair.type] = (pair.rag, pair.skill);
            }

            LoadCatalog();
            LoadCustomKnowledge();
        }

        // Escanea {customPath}/rag y {customPath}/skill: cada archivo <tipo>_<contexto>.md se suma al
        // conocimiento del tipo detectado (o al universal si el prefijo no matchea ningún tipo). Best-effort
        // y silencioso ante archivos malformados/ilegibles — mismo criterio que LoadCatalog: el conocimiento
        // custom es opcional, un archivo roto no debe tumbar el contexto.
        private void LoadCustomKnowledge()
        {
            if (string.IsNullOrEmpty(_customPath)) return;

            var extraUniversalRag = LoadCustomFolder(Path.Combine(_customPath, "rag"), _customTypeRag);
            if (!string.IsNullOrEmpty(extraUniversalRag))
                _universalRag = (_universalRag ?? string.Empty) + extraUniversalRag;

            var extraUniversalSkill = LoadCustomFolder(Path.Combine(_customPath, "skill"), _customTypeSkill);
            if (!string.IsNullOrEmpty(extraUniversalSkill))
                _universalSkill = (_universalSkill ?? string.Empty) + extraUniversalSkill;
        }

        private string LoadCustomFolder(string folder, Dictionary<string, string> perTypeOut)
        {
            if (!Directory.Exists(folder)) return null;

            var universalSb = new StringBuilder();
            var perType = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in Directory.GetFiles(folder, "*.md").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string content;
                try { content = File.ReadAllText(file, Encoding.UTF8); }
                catch { continue; }
                if (string.IsNullOrWhiteSpace(content)) continue;

                var name = Path.GetFileNameWithoutExtension(file);
                var idx = name.IndexOf('_');
                var typePrefix = idx > 0 ? name.Substring(0, idx) : null;
                var matchedType = !string.IsNullOrEmpty(typePrefix)
                    ? _typeMap.Keys.FirstOrDefault(t => string.Equals(t, typePrefix, StringComparison.OrdinalIgnoreCase))
                    : null;

                if (matchedType != null)
                {
                    if (!perType.TryGetValue(matchedType, out var sb)) { sb = new StringBuilder(); perType[matchedType] = sb; }
                    sb.AppendLine(content);
                    sb.AppendLine();
                }
                else
                {
                    universalSb.AppendLine(content);
                    universalSb.AppendLine();
                }
            }

            foreach (var kv in perType)
                perTypeOut[kv.Key] = kv.Value.ToString();

            return universalSb.Length == 0 ? null : universalSb.ToString();
        }

        private void LoadCatalog()
        {
            try
            {
                var path = Path.Combine(_knowledgePath, "knowledge_catalog.json");
                if (!File.Exists(path)) return;
                var root = JObject.Parse(File.ReadAllText(path, Encoding.UTF8));
                var entries = root["entries"] as JArray;
                if (entries == null) return;
                foreach (var e in entries)
                {
                    var folder = (string)e["folder"];
                    var file   = (string)e["file"];
                    if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(file)) continue;
                    var entry = new CatalogEntry
                    {
                        Folder   = folder,
                        File     = file,
                        Priority = (int?)e["priority"] ?? 0
                    };
                    if (e["keywords"] is JArray kws)
                        foreach (var k in kws)
                        {
                            var kw = (string)k;
                            if (!string.IsNullOrWhiteSpace(kw)) entry.Keywords.Add(kw);
                        }
                    _catalog.Add(entry);
                }
            }
            catch (Exception ex) { Log.Warn($"[LoadCatalog] catálogo opcional no cargó, se pierde el RAG por mención: {ex.Message}."); }
        }

        public string GetUniversalRag(string prompt = null) =>
            BuildUniversal(p => p.rag, _universalRag, prompt);

        public string GetUniversalSkills(string prompt = null) =>
            BuildUniversal(p => p.skill, _universalSkill, prompt);

        // 'prompt' null → comportamiento histórico: todos los pares universales + el custom, sin
        // filtrar (Sentinel y los tests existentes dependen de esto). 'prompt' no vacío → cada par
        // universal solo entra si alguna de sus keywords aparece en el prompt; el custom del usuario
        // siempre entra (no tiene keywords propias, es contenido explícito del usuario).
        private string BuildUniversal(Func<(string rag, string skill, string[] keywords), string> pick,
            string customContent, string prompt)
        {
            var sb = new StringBuilder();
            var lower = string.IsNullOrWhiteSpace(prompt) ? null : prompt.ToLowerInvariant();

            foreach (var p in _universalPairContent)
            {
                var content = pick(p);
                if (string.IsNullOrEmpty(content)) continue;
                if (lower != null && (p.keywords == null || !p.keywords.Any(k => lower.Contains(k.ToLowerInvariant()))))
                    continue;
                sb.AppendLine(content);
                sb.AppendLine();
            }

            if (!string.IsNullOrEmpty(customContent)) sb.Append(customContent);
            return sb.Length == 0 ? null : sb.ToString();
        }

        // Trae documentos RAG cuyas keywords aparecen en el prompt (selección por MENCIÓN), además del
        // RAG del tipo en foco (excludeFile, ya cargado). Ordena por keywords-coincidentes y prioridad.
        public string GetMentionedRag(string prompt, string excludeType)
        {
            if (!HasKnowledge || _catalog.Count == 0 || string.IsNullOrWhiteSpace(prompt)) return null;

            // El RAG del tipo en foco ya va en su propia sección: lo excluimos para no duplicarlo.
            string excludeFile = null;
            if (!string.IsNullOrEmpty(excludeType) && _typeMap.TryGetValue(excludeType, out var p)) excludeFile = p.rag;

            const int MaxDocs = 3, MaxBytes = 30000;
            var lower = prompt.ToLowerInvariant();

            var scored = new List<KeyValuePair<CatalogEntry, int>>();
            foreach (var e in _catalog)
            {
                if (!string.Equals(e.Folder, "rag", StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(excludeFile) && string.Equals(e.File, excludeFile, StringComparison.OrdinalIgnoreCase)) continue;

                int hits = 0;
                foreach (var kw in e.Keywords)
                    if (kw.Length >= 3 && lower.Contains(kw.ToLowerInvariant())) hits++;
                if (hits > 0) scored.Add(new KeyValuePair<CatalogEntry, int>(e, hits));
            }
            if (scored.Count == 0) return null;

            var ordered = scored
                .OrderByDescending(s => s.Value)
                .ThenByDescending(s => s.Key.Priority)
                .ToList();

            var sb = new StringBuilder();
            int used = 0, docs = 0;
            foreach (var s in ordered)
            {
                if (docs >= MaxDocs) break;
                var content = ReadFile(s.Key.Folder, s.Key.File);
                if (string.IsNullOrEmpty(content)) continue;
                if (docs > 0 && used + content.Length > MaxBytes) break;
                sb.AppendLine(content);
                sb.AppendLine();
                used += content.Length;
                docs++;
            }
            return sb.Length == 0 ? null : sb.ToString();
        }

        public string GetTypeRag(string objectType)
        {
            return GetTypeRagWithDeps(objectType, null);
        }

        public string GetTypeSkill(string objectType)
        {
            if (string.IsNullOrWhiteSpace(objectType)) return null;
            if (!_typeMap.TryGetValue(objectType, out var pair)) return null;
            return Combine(ReadFile("skill", pair.skill), _customTypeSkill.TryGetValue(objectType, out var custom) ? custom : null);
        }

        private static string Combine(string baseContent, string extra)
        {
            if (string.IsNullOrEmpty(extra)) return baseContent;
            if (string.IsNullOrEmpty(baseContent)) return extra;
            return baseContent + Environment.NewLine + extra;
        }

        // Resuelve dependencias declaradas en frontmatter YAML de los RAGs.
        // Si un RAG declara `depends_on: [genexus-events-rag.md]`, el loader carga
        // automáticamente el RAG dependido y lo antepone al contenido principal.
        // La carga es recursiva: si la dependencia a su vez declara otras dependencias,
        // también se cargan transitivamente. Usa un HashSet para evitar ciclos infinitos.
        private string GetTypeRagWithDeps(string objectType, HashSet<string> visited)
        {
            if (string.IsNullOrWhiteSpace(objectType)) return null;
            if (!_typeMap.TryGetValue(objectType, out var pair)) return null;
            if (visited == null) visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!visited.Add(pair.rag)) return null; // ciclo detectado

            var content = ReadFile("rag", pair.rag);
            if (string.IsNullOrEmpty(content)) return null;

            var (body, deps) = ParseFrontMatter(content);
            var sb = new StringBuilder();

            // Cargar dependencias recursivamente (se anteponen al contenido principal)
            if (deps != null && deps.Length > 0)
            {
                foreach (var depFile in deps)
                    LoadDepFileRecursive(depFile, visited, sb);
            }

            sb.Append(body);
            return Combine(sb.ToString(), _customTypeRag.TryGetValue(objectType, out var custom) ? custom : null);
        }

        // Carga un archivo de dependencia y, recursivamente, las dependencias que este declare.
        private void LoadDepFileRecursive(string fileName, HashSet<string> visited, StringBuilder sb)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return;
            if (!visited.Add(fileName)) return; // ciclo o ya cargado

            var depContent = ReadFile("rag", fileName);
            if (string.IsNullOrEmpty(depContent))
            {
                Log.Warn($"[GxBrain] Dependencia RAG '{fileName}' no encontrada o vacía — se omite.");
                return;
            }

            var (depBody, depDeps) = ParseFrontMatter(depContent);

            // Cargar sub-dependencias primero (profundidad primero, orden correcto)
            if (depDeps != null && depDeps.Length > 0)
            {
                foreach (var subDep in depDeps)
                    LoadDepFileRecursive(subDep, visited, sb);
            }

            sb.AppendLine(depBody);
            sb.AppendLine();
        }

        // Parsea frontmatter YAML entre líneas `---`. Extrae `depends_on` como array de strings.
        // Retorna (cuerpo sin frontmatter, array de dependencias).
        private static (string body, string[] deps) ParseFrontMatter(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return (content, null);
            var trimmed = content.TrimStart();
            if (!trimmed.StartsWith("---")) return (content, null);

            var endIdx = trimmed.IndexOf("---", 3);
            if (endIdx < 0) return (content, null);

            var yamlBlock = trimmed.Substring(3, endIdx - 3).Trim();
            var body = trimmed.Substring(endIdx + 3).TrimStart();

            string[] deps = null;
            foreach (var line in yamlBlock.Split('\n'))
            {
                var l = line.Trim();
                if (l.StartsWith("depends_on:"))
                {
                    var val = l.Substring("depends_on:".Length).Trim();
                    // Formato: [a.md, b.md] o a.md
                    val = val.Trim('[', ']');
                    deps = val.Split(',')
                        .Select(s => s.Trim().Trim('"', '\''))
                        .Where(s => !string.IsNullOrEmpty(s))
                        .ToArray();
                    break;
                }
            }
            return (body, deps);
        }

        public IReadOnlyList<string> GetAvailableTypes()
        {
            return _typeMap.Keys.ToList().AsReadOnly();
        }

        private string LoadFiles(string folder, IEnumerable<string> files)
        {
            if (!HasKnowledge) return null;
            var sb = new StringBuilder();
            foreach (var file in files)
            {
                var content = ReadFile(folder, file);
                if (!string.IsNullOrEmpty(content))
                {
                    sb.AppendLine(content);
                    sb.AppendLine();
                }
            }
            return sb.ToString();
        }

        private string ReadFile(string folder, string fileName)
        {
            if (!HasKnowledge || string.IsNullOrWhiteSpace(fileName)) return null;

            var path = Path.Combine(_knowledgePath, folder, fileName);
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                return File.ReadAllText(path, Encoding.UTF8);
            }
            catch
            {
                return null;
            }
        }

        // ── Scaffold del conocimiento custom ────────────────────────────────────

        // Crea {customPath}/rag, {customPath}/skill y un README.md dentro de cada una explicando la
        // convención <tipo>_<contexto>.md y listando los tipos personalizables. Se llama al arrancar el
        // MCP (una vez por sesión de GeneXus) para que la carpeta exista y quede documentada aunque el
        // usuario nunca la haya usado. El README se regenera siempre (es documentación, no dato del
        // usuario) para reflejar la lista de tipos vigente; best-effort, no debe romper el arranque.
        public static void EnsureCustomKnowledgeScaffold(string customPath)
        {
            if (string.IsNullOrEmpty(customPath)) return;
            try
            {
                var ragDir = Path.Combine(customPath, "rag");
                var skillDir = Path.Combine(customPath, "skill");
                Directory.CreateDirectory(ragDir);
                Directory.CreateDirectory(skillDir);

                File.WriteAllText(Path.Combine(ragDir, "README.md"), BuildScaffoldReadme("RAG"), Encoding.UTF8);
                File.WriteAllText(Path.Combine(skillDir, "README.md"), BuildScaffoldReadme("skill"), Encoding.UTF8);
            }
            catch { /* scaffold opcional, best-effort */ }
        }

        private static string BuildScaffoldReadme(string kind)
        {
            var isRag = string.Equals(kind, "RAG", StringComparison.OrdinalIgnoreCase);
            var sb = new StringBuilder();
            sb.AppendLine($"# {kind} personalizado de GxBrain");
            sb.AppendLine();
            sb.AppendLine(isRag
                ? "Documentación/referencia adicional que GxBrain incluye en el contexto del LLM al trabajar con un tipo de objeto."
                : "Instrucciones de comportamiento adicionales que GxBrain usa al crear/corregir código de un tipo de objeto.");
            sb.AppendLine();
            sb.AppendLine("## Convención de nombre");
            sb.AppendLine();
            sb.AppendLine("`<tipo>_<contexto>.md` — ejemplo: `procedure_seguridad.md`, `procedure_reglas.md`, `transaction_auditoria.md`.");
            sb.AppendLine();
            sb.AppendLine("- **`<tipo>`**: uno de los tipos de objeto GeneXus listados abajo (no distingue mayúsculas/minúsculas).");
            sb.AppendLine("- **`<contexto>`**: libre, solo para organizar — puedes tener varios archivos por tipo.");
            sb.AppendLine();
            sb.AppendLine("El contenido de cada archivo se **suma** al conocimiento base del plugin para ese tipo — nunca lo reemplaza.");
            sb.AppendLine();
            sb.AppendLine("Si el prefijo no matchea ningún tipo de la lista (ej. `seguridad_general.md`), el archivo se trata como");
            sb.AppendLine("**universal**: se suma al conocimiento que aplica siempre, sin importar el tipo de objeto en foco.");
            sb.AppendLine();
            sb.AppendLine("## Tipos personalizables");
            sb.AppendLine();
            foreach (var pair in TypePairs)
                sb.AppendLine($"- `{pair.type}`");
            sb.AppendLine();
            sb.AppendLine("Este README se regenera automáticamente al arrancar GxBrain — no lo edites, tus archivos `<tipo>_<contexto>.md` no se tocan.");
            return sb.ToString();
        }
    }
}
