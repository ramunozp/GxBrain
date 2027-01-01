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
            ("Attribute", "genexus-attribute-rag.md", "genexus-attribute.md"),
            ("Index", "genexus-index-rag.md", "genexus-index.md"),
            ("Folder", "genexus-folder-rag.md", "genexus-folder.md"),
            ("WorkWith", "genexus-workwith-rag.md", "genexus-workwith.md"),
        };

        // Alias de nombre de tipo: el inventario usa TypeDescriptor.Name del SDK (KbReader.AppendObjectInfo),
        // que no siempre coincide con la clave de TypePairs. Verificados contra kb-inventory.json real:
        // DesignSystem, Attribute, Index, Folder, WorkWithPlus, WorkWithPlus for Web Template, ThemeClass.
        // "Group" (SubTypeGroup) y "API" son inferidos (no aparecen en los inventarios disponibles).
        private static readonly Dictionary<string, string> TypeAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "DesignSystem", "DSO" },
            { "API", "APIObject" },
            { "Group", "SubTypeGroup" },
            { "ThemeClass", "Theme" },
            { "WorkWithPlus", "WorkWith" },
            { "WorkWithPlus for Web Template", "WorkWith" },
            { "Work With", "WorkWith" },
            { "BusinessComponent", "BC" },
            { "Data Provider", "DataProvider" },
            { "URL Rewrite", "URLRewrite" },
        };

        // Devuelve la clave canónica de _typeMap para un nombre de tipo (directo o por alias), o null.
        private string ResolveType(string objectType)
        {
            if (string.IsNullOrWhiteSpace(objectType)) return null;
            var t = objectType.Trim();
            if (_typeMap.ContainsKey(t)) return _typeMap.Keys.First(k => string.Equals(k, t, StringComparison.OrdinalIgnoreCase));
            if (TypeAliases.TryGetValue(t, out var canon) && _typeMap.ContainsKey(canon)) return canon;
            return null;
        }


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
                catch (Exception ex) { Log.Warn($"[LoadCustomFolder] no se pudo leer '{file}': {ex.Message}."); continue; }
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

        public string GetUniversalSkills(string prompt = null)
        {
            var skills = BuildUniversal(p => p.skill, _universalSkill, prompt);
#if GX16
            // Siempre, con o sin prompt: el LLM debe saber qué objetos no existen en GeneXus 16.
            skills = GxVersionKnowledge.Gx16Notice + (string.IsNullOrEmpty(skills) ? string.Empty : "\n" + skills);
#endif
            return skills;
        }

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
                if (lower != null && (p.keywords == null || !p.keywords.Any(k => KeywordMatches(lower, k))))
                    continue;
                sb.AppendLine(content);
                sb.AppendLine();
            }

            if (!string.IsNullOrEmpty(customContent)) sb.Append(customContent);
            return sb.Length == 0 ? null : sb.ToString();
        }

        // Tope por llamada de los docs traídos por MENCIÓN (chars). El primer doc TAMBIÉN lo respeta
        // (antes solo se aplicaba a partir del segundo): si no cabe, se recorta por secciones '##'.
        private const int MentionMaxDocs = 3;
        private const int MentionRagMaxChars = 30000;
        private const int MentionSkillMaxChars = 12000;

        // Tope de dependencias de front-matter (depends_on): por archivo y total por tipo.
        private const int DepMaxCharsEach = 8000;
        private const int DepMaxCharsTotal = 20000;

        // Si el prompt trata de estos temas, el skill (breve) se prefiere frente al RAG gigante
        // (genexus-gxtools-rag.md pesa ~68K chars; genexus-gxtools.md es la guía de uso).
        private static readonly string[] PreferSkillOverRag = { "genexus-gxtools-rag.md" };

        private static readonly System.Text.RegularExpressions.Regex AmpersandVar =
            new System.Text.RegularExpressions.Regex(@"(?<![\p{L}\d_&])&[\p{L}_]", System.Text.RegularExpressions.RegexOptions.Compiled);

        // Coincidencia de keyword contra el prompt en minúsculas. "&" solo cuenta como variable GeneXus
        // (&nombre) — un "&" suelto o dentro de una palabra ("R&D") no debe activar el RAG de variables.
        private static bool KeywordMatches(string lowerPrompt, string keyword)
        {
            if (string.IsNullOrEmpty(keyword)) return false;
            if (keyword == "&") return AmpersandVar.IsMatch(lowerPrompt);
            return lowerPrompt.Contains(keyword.ToLowerInvariant());
        }

        private List<KeyValuePair<CatalogEntry, int>> ScoreCatalog(string lowerPrompt)
        {
            var scored = new List<KeyValuePair<CatalogEntry, int>>();
            foreach (var e in _catalog)
            {
                int hits = 0;
                foreach (var kw in e.Keywords)
                    if (kw.Length >= 3 && KeywordMatches(lowerPrompt, kw)) hits++;
                if (hits > 0) scored.Add(new KeyValuePair<CatalogEntry, int>(e, hits));
            }
            return scored
                .OrderByDescending(s => s.Value)
                .ThenByDescending(s => s.Key.Priority)
                .ToList();
        }

        private static string DerivedSkillFile(string ragFile) =>
            ragFile != null && ragFile.EndsWith("-rag.md", StringComparison.OrdinalIgnoreCase)
                ? ragFile.Substring(0, ragFile.Length - "-rag.md".Length) + ".md"
                : null;

        private bool SkillExists(string skillFile) =>
            !string.IsNullOrEmpty(skillFile) && File.Exists(Path.Combine(_knowledgePath, "skill", skillFile));

        // Trae documentos RAG cuyas keywords aparecen en el prompt (selección por MENCIÓN), además del
        // RAG del tipo en foco (excludeFile, ya cargado). Ordena por keywords-coincidentes y prioridad.
        public string GetMentionedRag(string prompt, string excludeType)
        {
            if (!HasKnowledge || _catalog.Count == 0 || string.IsNullOrWhiteSpace(prompt)) return null;

            // El RAG del tipo en foco ya va en su propia sección: lo excluimos para no duplicarlo.
            string excludeFile = null;
            var canon = ResolveType(excludeType);
            if (canon != null) excludeFile = _typeMap[canon].rag;

            var lower = prompt.ToLowerInvariant();
            var sb = new StringBuilder();
            int used = 0, docs = 0;
            foreach (var s in ScoreCatalog(lower))
            {
                if (docs >= MentionMaxDocs) break;
                var e = s.Key;
                if (!string.Equals(e.Folder, "rag", StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(excludeFile) && string.Equals(e.File, excludeFile, StringComparison.OrdinalIgnoreCase)) continue;
                // RAG gigante con skill breve equivalente: el skill entra por GetMentionedSkills.
                if (PreferSkillOverRag.Contains(e.File, StringComparer.OrdinalIgnoreCase) && SkillExists(DerivedSkillFile(e.File))) continue;

                var content = ReadFile(e.Folder, e.File);
                if (string.IsNullOrEmpty(content)) continue;
                content = StripLeadingComments(content);
                var room = MentionRagMaxChars - used;
                if (room < 1500) break;
                if (content.Length > room)
                {
                    if (docs > 0) break;   // los siguientes no se recortan: o caben enteros o se omiten
                    Log.Warn($"[GetMentionedRag] '{e.File}' ({content.Length} chars) excede el tope de {room}: se recorta por secciones.");
                    content = KnowledgeTrimmer.TrimToBudget(content, room, lower);
                }
                sb.AppendLine(content);
                sb.AppendLine();
                used += content.Length;
                docs++;
            }
            return sb.Length == 0 ? null : sb.ToString();
        }

        // Skills traídos por MENCIÓN: entradas del catálogo con folder "skill", o el skill derivado
        // (genexus-X-rag.md → genexus-X.md) de una entrada RAG que matchea. Excluye el skill del tipo en
        // foco y los skills universales (ya tienen su propio filtro por keywords). Mismo tope de docs.
        public string GetMentionedSkills(string prompt, string excludeType)
        {
            if (!HasKnowledge || _catalog.Count == 0 || string.IsNullOrWhiteSpace(prompt)) return null;

            var exclude = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var canon = ResolveType(excludeType);
            if (canon != null) exclude.Add(_typeMap[canon].skill);
            foreach (var u in UniversalPairs) exclude.Add(u.skill);

            var lower = prompt.ToLowerInvariant();
            var sb = new StringBuilder();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int used = 0, docs = 0;
            foreach (var s in ScoreCatalog(lower))
            {
                if (docs >= MentionMaxDocs) break;
                var e = s.Key;
                string skillFile;
                if (string.Equals(e.Folder, "skill", StringComparison.OrdinalIgnoreCase)) skillFile = e.File;
                else if (string.Equals(e.Folder, "rag", StringComparison.OrdinalIgnoreCase)) skillFile = DerivedSkillFile(e.File);
                else continue;
                if (string.IsNullOrEmpty(skillFile) || exclude.Contains(skillFile) || !seen.Add(skillFile)) continue;

                var content = ReadFile("skill", skillFile);
                if (string.IsNullOrEmpty(content)) continue;
                content = StripLeadingComments(content);
                var room = MentionSkillMaxChars - used;
                if (room < 1500) break;
                if (content.Length > room)
                {
                    if (docs > 0) break;
                    Log.Warn($"[GetMentionedSkills] '{skillFile}' ({content.Length} chars) excede el tope de {room}: se recorta por secciones.");
                    content = KnowledgeTrimmer.TrimToBudget(content, room, lower);
                }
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
            var canon = ResolveType(objectType);
            if (canon == null) return null;
            var pair = _typeMap[canon];
            return Combine(ReadFile("skill", pair.skill), _customTypeSkill.TryGetValue(canon, out var custom) ? custom : null);
        }

        private static string Combine(string baseContent, string extra)
        {
            if (string.IsNullOrEmpty(extra)) return baseContent;
            if (string.IsNullOrEmpty(baseContent)) return extra;
            return baseContent + Environment.NewLine + extra;
        }

        // Resuelve dependencias declaradas en front-matter YAML de los RAGs.
        // Si un RAG declara `depends_on: [genexus-events-rag.md]`, el loader carga
        // automáticamente el RAG dependido y lo antepone al contenido principal.
        // La carga es recursiva y usa un HashSet para evitar ciclos y duplicados; cada dependencia y
        // el total de dependencias tienen tope (DepMaxCharsEach / DepMaxCharsTotal).
        private string GetTypeRagWithDeps(string objectType, HashSet<string> visited)
        {
            var canon = ResolveType(objectType);
            if (canon == null) return null;
            var pair = _typeMap[canon];
            if (visited == null) visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!visited.Add(pair.rag)) return null; // ciclo detectado

            var content = ReadFile("rag", pair.rag);
            if (string.IsNullOrEmpty(content)) return null;

            var (body, deps) = ParseFrontMatter(content);
            var sb = new StringBuilder();

            if (deps != null && deps.Length > 0)
            {
                var budget = new int[] { DepMaxCharsTotal };
                foreach (var depFile in deps)
                    LoadDepFileRecursive(depFile, visited, sb, budget);
            }

            sb.Append(body);
            return Combine(sb.ToString(), _customTypeRag.TryGetValue(canon, out var custom) ? custom : null);
        }

        // Carga un archivo de dependencia y, recursivamente, las dependencias que este declare.
        // 'budget[0]' = chars restantes para dependencias de este tipo (compartido por referencia).
        private void LoadDepFileRecursive(string fileName, HashSet<string> visited, StringBuilder sb, int[] budget)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return;
            fileName = Path.GetFileName(fileName);   // solo nombre: sin rutas relativas fuera de rag/
            if (!visited.Add(fileName)) return; // ciclo o ya cargado

            var depContent = ReadFile("rag", fileName);
            if (string.IsNullOrEmpty(depContent))
            {
                Log.Warn($"[GxBrain] Dependencia RAG '{fileName}' no encontrada o vacía — se omite.");
                return;
            }

            var (depBody, depDeps) = ParseFrontMatter(depContent);

            // Sub-dependencias primero (profundidad primero, orden correcto)
            if (depDeps != null && depDeps.Length > 0)
            {
                foreach (var subDep in depDeps)
                    LoadDepFileRecursive(subDep, visited, sb, budget);
            }

            if (budget[0] < 1000)
            {
                Log.Warn($"[GxBrain] Dependencia RAG '{fileName}' omitida: se agotó el tope de {DepMaxCharsTotal} chars de dependencias.");
                return;
            }
            var max = Math.Min(DepMaxCharsEach, budget[0]);
            if (depBody.Length > max)
            {
                Log.Warn($"[GxBrain] Dependencia RAG '{fileName}' ({depBody.Length} chars) recortada a {max}.");
                depBody = KnowledgeTrimmer.TrimToBudget(depBody, max, null);
            }
            budget[0] -= depBody.Length;
            sb.AppendLine(depBody);
            sb.AppendLine();
        }

        // Quita comentarios HTML / líneas vacías iniciales (ej. "<!-- creado por RAMP -->", "<!-- skill -->").
        private static string StripLeadingComments(string content)
        {
            if (string.IsNullOrEmpty(content)) return content;
            var lines = content.TrimStart('\uFEFF').Replace("\r\n", "\n").Split('\n');
            int i = SkipHeaderLines(lines, 0);
            return i == 0 ? content.TrimStart('\uFEFF') : string.Join("\n", lines.Skip(i));
        }

        // Índice de la primera línea que no es vacía ni comentario HTML (soporta comentarios multilínea).
        private static int SkipHeaderLines(string[] lines, int start)
        {
            int i = start;
            while (i < lines.Length)
            {
                var l = lines[i].Trim();
                if (l.Length == 0) { i++; continue; }
                if (l.StartsWith("<!--"))
                {
                    while (i < lines.Length && !lines[i].Contains("-->")) i++;
                    i++;
                    continue;
                }
                break;
            }
            return i;
        }

        // Parsea front-matter YAML entre líneas `---`, tolerando comentarios HTML / líneas vacías ANTES
        // del primer `---` (los RAG empiezan con "<!-- creado por RAMP -->"). Extrae `depends_on`.
        // Retorna (cuerpo sin comentario inicial ni front-matter, array de dependencias).
        private static (string body, string[] deps) ParseFrontMatter(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return (content, null);
            var lines = content.TrimStart('\uFEFF').Replace("\r\n", "\n").Split('\n');
            int start = SkipHeaderLines(lines, 0);
            if (start >= lines.Length || lines[start].Trim() != "---")
                return (start == 0 ? content.TrimStart('\uFEFF') : string.Join("\n", lines.Skip(start)), null);

            int end = -1;
            for (int j = start + 1; j < lines.Length; j++)
                if (lines[j].Trim() == "---") { end = j; break; }
            if (end < 0) return (content, null);

            string[] deps = null;
            for (int j = start + 1; j < end; j++)
            {
                var l = lines[j].Trim();
                if (!l.StartsWith("depends_on:")) continue;
                var val = l.Substring("depends_on:".Length).Trim().Trim('[', ']');
                deps = val.Split(',')
                    .Select(x => x.Trim().Trim('"', '\''))
                    .Where(x => !string.IsNullOrEmpty(x))
                    .ToArray();
                break;
            }
            var body = string.Join("\n", lines.Skip(end + 1)).TrimStart();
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
            // Build GX16: los documentos de objetos que no existen en GeneXus 16 no se entregan (ver GxVersionKnowledge).
            if (GxVersionKnowledge.IsExcluded(fileName)) return null;

            var path = Path.Combine(_knowledgePath, folder, fileName);
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                return File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Log.Warn($"[ReadFile] no se pudo leer '{path}': {ex.Message}.");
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
            catch (Exception ex) { Log.Warn($"[EnsureCustomKnowledgeScaffold] scaffold opcional no se creó: {ex.Message}."); }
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
