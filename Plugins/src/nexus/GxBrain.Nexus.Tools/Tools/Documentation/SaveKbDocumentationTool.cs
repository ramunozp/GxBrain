using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Infrastructure;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Design;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Escribe el reporte .md ya redactado (a partir de generate_kb_documentation) en el
    /// environment activo: {environment}/web/GxBrain/docs/Reporte-{fecha_hora}/{tipo}.md — cada
    /// corrida vive en su propia carpeta (funcional.html, tecnico.html y SVG/ juntos, separados
    /// de corridas anteriores). Vista funcional y técnica son reportes separados — llamar una
    /// vez por cada uno. El contenido llega completo desde el LLM; esta tool solo persiste el
    /// archivo.
    /// </summary>
    public class SaveKbDocumentationTool : KbToolBase
    {
        public override string Name => "save_kb_documentation";

        public override string Description =>
            "Guarda un reporte de documentación de KB (markdown ya generado, típicamente a partir " +
            "de generate_kb_documentation) como archivo .md en el environment activo, carpeta " +
            "web/GxBrain/docs/Reporte-{fecha_hora}/. Vista funcional y vista técnica son reportes " +
            "SEPARADOS: si el usuario pide ambas, llamar esta tool dos veces (una con " +
            "reportType=tecnico, otra con reportType=funcional). El nombre de archivo (tecnico.md " +
            "o funcional.md) y la carpeta de la corrida los genera la tool automáticamente.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("reportType", "string", "Tipo de reporte a guardar",
                new List<string> { "tecnico", "funcional" }),
            Required("markdown", "string",
                "Contenido del reporte (o de esta parte del reporte) en Markdown."),
            Optional("mode", "string",
                "'create' (default) inicia un reporte nuevo; 'append' agrega estas secciones al " +
                "final del reporte del mismo tipo iniciado en esta corrida — usar para escribir " +
                "reportes largos en partes (una fase por grupo de secciones) sin recortar contenido."),
            Optional("isFinal", "boolean",
                "true (default) = el reporte quedó completo: genera el visor HTML y los SVG. " +
                "false = vendrán más partes con mode=append; se pospone la generación del visor.")
        );

        // No modifica objetos de la KB (solo escribe un archivo externo en web/GxBrain/docs),
        // así que se marca IsReadOnly=true para que el MCP la ejecute directo (GxToolsWrapper.Invoke)
        // en vez de rutearla por ExecuteWriteAction, que SIEMPRE acumula en el batch de diff/approval
        // sin importar RequiresDiffApproval (ver GxBrainCoordinator.ExecuteWriteAction).
        public override bool IsReadOnly => true;
        public override bool RequiresDiffApproval => false;

        // Último archivo por tipo de reporte (para mode=append entre fases de una misma corrida).
        private static readonly object AppendLock = new object();
        private static readonly Dictionary<string, string> LastReportFile =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Opcionales: solo DocumentationPipeline (capa Plugin) los pasa — ahí SÍ hay un LLM vivo
        // para reparar diagramas D2 que 'd2 validate' marque como rotos. El registro del MCP
        // (ToolRegistry, para cuando el propio agente llama a save_kb_documentation) instancia
        // esta tool sin argumentos: la reparación se omite ahí, los diagramas quedan sin validar.
        private readonly ILlmRunner _llmRunner;
        private readonly string _model;
        private readonly bool _sketch;
        private readonly bool _shadow;

        // Carpeta de esta corrida (docs/Reporte-{fecha_hora}/) — la fija DocumentationPipeline,
        // una sola vez por Run(), para que funcional.html y tecnico.html de la misma corrida
        // queden juntos. Si es null (llamada directa vía MCP, sin pipeline), esta tool genera
        // la suya propia — sigue quedando aislada, solo que no comparte carpeta con su par.
        private readonly string _runFolder;

        // Callback opcional para mostrar más detalle en el TEXTO que acompaña la barra de
        // progreso del chat durante el paso final (isFinal=true) — ahí es donde corre la
        // reparación de diagramas D2, que puede tardar bastante en KBs grandes y antes no
        // mostraba ningún detalle (pedido explícito 2026-07-16). Solo DocumentationPipeline lo
        // pasa; por MCP/Terminal queda null (no rompe nada, D2RepairService lo trata como no-op).
        private readonly Action<string> _onProgress;

        public SaveKbDocumentationTool(ILlmRunner llmRunner = null, string model = null, bool sketch = false,
            bool shadow = false, string runFolder = null, Action<string> onProgress = null)
        {
            _llmRunner = llmRunner;
            _model = model;
            _sketch = sketch;
            _shadow = shadow;
            _runFolder = runFolder;
            _onProgress = onProgress;
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string reportType = GetString(parameters, "reportType");
            string markdown   = GetString(parameters, "markdown");
            string mode       = (GetString(parameters, "mode") ?? "create").Trim().ToLowerInvariant();
            bool   isFinal    = GetBool(parameters, "isFinal", true);

            if (!string.Equals(reportType, "tecnico", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(reportType, "funcional", StringComparison.OrdinalIgnoreCase))
            {
                return ToolResult.Fail("reportType inválido. Valores permitidos: tecnico, funcional.");
            }

            string reportName = reportType.ToLowerInvariant();

            Log.Info($"[Sesión {session.SessionId}] Guardando reporte '{reportName}' " +
                     $"(mode={mode}, isFinal={isFinal}).");
            try
            {
                var envDir = DesignStore.ResolveEnvDir();
                if (string.IsNullOrEmpty(envDir))
                    return ToolResult.Fail("No hay environment activo para guardar la documentación.");

                var docsDir  = DesignPaths.KbDocumentationDir(envDir);
                var runFolder = _runFolder ?? ("Reporte-" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                var dir  = DesignPaths.KbDocumentationRunDir(envDir, runFolder);
                var file = Path.Combine(dir, reportName + ".md");
                Directory.CreateDirectory(dir);

                lock (AppendLock)
                {
                    if (mode == "append")
                    {
                        // Continuar el reporte iniciado en esta corrida; si el proceso se
                        // reinició entre fases, caer al más reciente del mismo tipo en disco
                        // (busca entre todas las carpetas Reporte-*/ de docs/).
                        if (!LastReportFile.TryGetValue(reportType, out var prev) || !File.Exists(prev))
                            prev = FindNewestReport(docsDir, reportType);
                        if (prev == null)
                            return ToolResult.Fail(
                                "mode=append sin un reporte previo de tipo '" + reportType + "'. " +
                                "Iniciar primero con mode=create.");
                        file = prev;
                        reportName = Path.GetFileNameWithoutExtension(file);
                        File.AppendAllText(file, "\n\n" + markdown, Encoding.UTF8);
                    }
                    else
                    {
                        File.WriteAllText(file, markdown, Encoding.UTF8);
                    }
                    LastReportFile[reportType] = file;
                }

                if (!isFinal)
                {
                    // Secciones/subsecciones YA escritas, LEÍDAS DEL ARCHIVO REAL (no algo que el
                    // LLM tenga que recordar de la conversación) — causa raíz del bug 2026-07-16
                    // (KB TravelAgency_GX16Course): sin este dato de hecho, en KBs grandes con
                    // muchas sub-fases el LLM terminaba re-escribiendo headings ya usados ("## 8.
                    // Reglas de negocio" repetido 6 veces) porque confiaba en su propia memoria de
                    // la conversación, que se degrada en sesiones largas.
                    var writtenSoFar = HeadingDeduplicator.ListHeadings(File.ReadAllText(file));
                    return ToolResult.Ok(new
                    {
                        reportType, reportName, filePath = file,
                        sectionsAlreadyWritten = writtenSoFar,
                        pending = "Parcial guardado. Enviar las secciones restantes con mode=append " +
                                  "(isFinal=true en la última). sectionsAlreadyWritten lista los " +
                                  "números de sección/subsección YA usados en este reporte — NUNCA " +
                                  "volver a escribir un heading '## N.' o '### N.M' que ya esté en " +
                                  "esa lista; si una sección de esa lista sigue incompleta, " +
                                  "continuar su contenido directo, sin repetir el heading."
                    });
                }

                AppendFooter(file);
                markdown = File.ReadAllText(file);   // contenido completo acumulado para el visor

                // En KBs grandes con muchas sub-fases, un heading numerado (## N. / ### N.M) puede
                // quedar repetido si una sub-fase no terminó de cubrir su sección y la siguiente
                // volvió a escribir el mismo título — bug real 2026-07-16 (KB
                // TravelAgency_GX16Course, "8. Reglas de negocio"/"8.1"/"9. Glosario" repetidos 6
                // veces). Se saca ANTES de guardar, no se confía solo en la instrucción del prompt.
                _onProgress?.Invoke("revisando numeración de secciones…");
                var deduped = HeadingDeduplicator.Deduplicate(markdown);
                if (!string.Equals(deduped, markdown, StringComparison.Ordinal))
                {
                    File.WriteAllText(file, deduped, Encoding.UTF8);
                    markdown = deduped;
                }

                // Valida TODOS los diagramas D2 con 'd2 validate' (binario standalone empaquetado
                // con el plugin, sin Node/navegador) y, si encuentra al menos uno roto, le pide al
                // LLM que lo corrija — ANTES de generar el visor. El .md guardado en disco
                // conserva el código D2 fuente (reparado), portable/editable.
                _onProgress?.Invoke("validando diagramas D2…");
                var repaired = D2RepairService.Repair(_llmRunner, session, _model, markdown, _onProgress);
                if (!string.Equals(repaired, markdown, StringComparison.Ordinal))
                {
                    File.WriteAllText(file, repaired, Encoding.UTF8);
                    markdown = repaired;
                }

                // Visor HTML autocontenido (SVGs pre-renderizados server-side con d2.exe +
                // zoom/pan/pantalla completa + CSS de impresión). Best-effort: si faltan los
                // assets del viewer, queda solo el .md.
                _onProgress?.Invoke("generando el visor HTML (renderizando diagramas a SVG)…");
                string htmlFile = TryWriteHtmlViewer(dir, reportName, markdown);

                // Diagramas como .svg sueltos (para Word/Confluence): D2 ya los renderizó al
                // generar el visor — se vuelven a extraer del mismo render, sin navegador.
                var svgFiles = TryExportDiagramSvgs(markdown, dir, reportName);

                // El .md solo existía como archivo de trabajo mientras se acumulaban las
                // secciones (mode=append, con resiliencia si el proceso se reinicia a mitad de
                // camino) — el entregable final es el .html, que ya tiene los diagramas
                // renderizados. Un .md abierto directo (VSCode, etc.) no puede mostrar los
                // bloques ```d2```, así que se descarta al terminar en vez de dejarlo como
                // artefacto confuso (decisión explícita del usuario 2026-07-16).
                // PERO solo si el HTML se generó de verdad: TryWriteHtmlViewer es best-effort y
                // puede devolver null (bug real 2026-07-16, KB TravelAgency_GX16Course: un
                // OutOfMemoryException al renderizar dejó el reporte funcional SIN .md y SIN
                // .html — "se guardó" según el log pero no había nada en la carpeta). Sin HTML,
                // el .md es el único entregable y hay que conservarlo.
                if (htmlFile != null)
                {
                    try { File.Delete(file); }
                    catch (Exception ex) { Log.Warn($"save_kb_documentation: no se pudo borrar el .md de trabajo '{file}'. {ex.Message}"); }
                }
                else
                {
                    Log.Warn($"save_kb_documentation: el visor HTML no se generó — se conserva '{file}' como entregable.");
                }

                return ToolResult.Ok(new
                {
                    reportType,
                    reportName,
                    htmlPath = htmlFile,
                    svgPaths = svgFiles
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en save_kb_documentation para '{reportName}'.", ex);
                throw;
            }
        }

        // ── Visor HTML ───────────────────────────────────────────────────────

        /// <summary>
        /// Genera {reportName}.html embebiendo el markdown (base64) + marked.js desde la carpeta
        /// viewer/ distribuida con el plugin — los diagramas D2 ya vienen renderizados a SVG
        /// (server-side, con d2.exe) ANTES de este paso, embebidos inline en el markdown que se
        /// codifica: el visor ya no necesita ejecutar ninguna librería de diagramas (a diferencia
        /// de Mermaid, que renderizaba client-side). Autocontenido: funciona offline y se puede
        /// compartir como archivo único. Devuelve la ruta o null si no se pudo.
        /// </summary>
        private string TryWriteHtmlViewer(string dir, string reportName, string markdown)
        {
            try
            {
                var viewerDir = ResolveViewerDir();
                if (viewerDir == null)
                {
                    Log.Warn("save_kb_documentation: carpeta viewer/ no encontrada — se omite el HTML.");
                    return null;
                }

                var template = File.ReadAllText(Path.Combine(viewerDir, "report-template.html"));
                var markedJs = File.ReadAllText(Path.Combine(viewerDir, "marked.min.js"));

                // Variante SOLO para el HTML: cada bloque ```d2``` reemplazado por su SVG ya
                // renderizado. El .md en disco (parámetro markdown, sin tocar) conserva el
                // código D2 fuente — portable/editable/re-renderizable.
                var markdownForHtml = D2Renderer.RenderForHtml(markdown, reportName);

                // El markdown va en base64 para que ningún contenido (</script>, comillas,
                // HTML embebido) pueda romper el documento.
                var mdB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(markdownForHtml));

                var html = template
                    .Replace("__TITLE__", reportName)
                    .Replace("__MARKDOWN_B64__", mdB64)
                    .Replace("/*__MARKED_JS__*/", markedJs);

                var htmlPath = Path.Combine(dir, reportName + ".html");
                File.WriteAllText(htmlPath, html, Encoding.UTF8);
                return htmlPath;
            }
            catch (Exception ex)
            {
                Log.Warn($"save_kb_documentation: no se pudo generar el visor HTML. {ex.Message}");
                return null;
            }
        }

        /// <summary>Pie de página del reporte terminado. Idempotente: no lo duplica si ya está.</summary>
        private static void AppendFooter(string file)
        {
            const string marker = "Generado por GxBrain by RAMP";
            var current = File.ReadAllText(file);
            if (current.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0) return;

            var footer = "\n\n---\n\n" +
                $"*{marker} — {DateTime.Now:dd/MM/yyyy HH:mm}*\n";
            File.AppendAllText(file, footer, Encoding.UTF8);
        }

        /// <summary>
        /// Reporte más reciente del tipo dado entre TODAS las carpetas Reporte-*/ de docs/
        /// (para append tras reinicio del proceso a mitad de una corrida).
        /// </summary>
        private static string FindNewestReport(string docsDir, string reportType)
        {
            try
            {
                return Directory.GetDirectories(docsDir, "Reporte-*")
                    .Select(d => Path.Combine(d, reportType.ToLowerInvariant() + ".md"))
                    .Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Guarda cada diagrama D2 del reporte como .svg suelto, dentro de la subcarpeta SVG/
        /// (para no ensuciar docs/ con cientos de archivos sueltos en reportes grandes) — para
        /// poder incrustarlos individualmente en Word/Confluence. D2 ya renderiza server-side
        /// (d2.exe), no hace falta navegador headless. Best-effort.
        /// </summary>
        private List<string> TryExportDiagramSvgs(string markdown, string dir, string reportName)
        {
            var result = new List<string>();
            try
            {
                var svgs = D2Renderer.RenderAllToSvgList(markdown, _sketch, _shadow);
                if (svgs.Count == 0) return result;

                var svgDir = Path.Combine(dir, "SVG");
                Directory.CreateDirectory(svgDir);
                for (int i = 0; i < svgs.Count; i++)
                {
                    var svgPath = Path.Combine(svgDir, $"{reportName}_diagrama_{i + 1}.svg");
                    File.WriteAllText(svgPath,
                        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + svgs[i], Encoding.UTF8);
                    result.Add(svgPath);
                }
                Log.Info($"save_kb_documentation: {svgs.Count} diagramas exportados a SVG (carpeta SVG/).");
            }
            catch (Exception ex)
            {
                Log.Warn($"save_kb_documentation: exportación SVG falló. {ex.Message}");
            }
            return result;
        }

        /// <summary>Ubica la carpeta viewer/ dentro del paquete instalado del plugin.</summary>
        internal static string ResolveViewerDir()
        {
            var gxDir = GeneXusLocator.FindProgramDir();
            if (string.IsNullOrEmpty(gxDir)) return null;

            foreach (var packagesFolder in new[] { "Packages", "Addins", "ExternalObjects" })
            {
                var candidate = Path.Combine(gxDir, packagesFolder, "GxBrain", "viewer");
                if (File.Exists(Path.Combine(candidate, "report-template.html")))
                    return candidate;
            }
            return null;
        }
    }
}
