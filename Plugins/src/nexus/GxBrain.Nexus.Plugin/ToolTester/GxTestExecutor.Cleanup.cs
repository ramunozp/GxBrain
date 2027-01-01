using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Infrastructure;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.ToolTester.TestData;

namespace GxBrain.Nexus.Plugin.ToolTester
{
    // Limpieza de objetos de prueba — ver GxTestExecutor.cs para la orquestación (RunCleanup).
    public partial class GxTestExecutor
    {
        // ── CLEANUP: eliminar objetos de prueba (se llama al cerrar la ventana) ─

        public void RunCleanup()
        {
            Log.Info("=== CLEANUP: eliminando objetos de prueba ===");
            try
            {
                var model = Artech.Architecture.UI.Framework.Services.UIServices.KB?.CurrentKB?.DesignModel;
                if (model == null)
                {
                    Log.Warn("Cleanup: no hay KB activa.");
                    OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] Cleanup: no hay KB activa.");
                    return;
                }

                // Eliminar también los atributos creados por Transaction ('{name}Id')
                var attrsToDelete = new List<string>();
                foreach (var obj in GxTestObjects.All)
                {
                    if (obj.Type == "Transaction")
                        attrsToDelete.Add(obj.Name + "Id");
                }

                // Eliminar objetos en orden inverso. Varias pasadas para respetar dependencias:
                // un objeto referenciado (ej. SDT con Output de DataProvider o vars &MiSdt) no se
                // puede borrar hasta que caigan sus referenciadores. Reintenta hasta que una pasada
                // no borre nada más (máx 3).
                var deleteTool = _registry.Get("delete_object");
                if (deleteTool != null)
                {
                    var pending = GxTestObjects.All.AsEnumerable().Reverse().ToList();
                    for (int pass = 1; pass <= 3 && pending.Count > 0; pass++)
                    {
                        var stillPending = new List<GxTestObjectDefinition>();
                        foreach (var obj in pending)
                        {
                            try
                            {
                                var result = deleteTool.Execute(_session, new Dictionary<string, object>
                                {
                                    { "objectName", obj.Name },
                                    { "objectType", obj.Type },
                                    { "confirm",    true }
                                });
                                if (result.Success)
                                {
                                    Log.Info($"Cleanup delete {obj.Type}:{obj.Name} → OK (pasada {pass})");
                                    OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   Eliminado: {obj.Type}:{obj.Name}");
                                }
                                else
                                {
                                    // Puede fallar por referencias aún vivas → reintentar en la próxima pasada
                                    stillPending.Add(obj);
                                    Log.Info($"Cleanup delete {obj.Type}:{obj.Name} → {result.Error} (reintenta pasada {pass + 1})");
                                }
                            }
                            catch (Exception ex)
                            {
                                stillPending.Add(obj);
                                Log.Warn($"Cleanup error al eliminar {obj.Type}:{obj.Name}: {ex.Message}");
                            }
                        }
                        // Si una pasada no borró nada, no tiene sentido seguir reintentando
                        if (stillPending.Count == pending.Count) break;
                        pending = stillPending;
                    }
                }

                // Eliminar atributos globales creados para Transactions
                foreach (var attrName in attrsToDelete)
                {
                    try
                    {
                        var attr = Artech.Genexus.Common.Objects.Attribute.GetAll(model)
                            .FirstOrDefault(a => string.Equals(a.Name, attrName,
                                System.StringComparison.OrdinalIgnoreCase));
                        if (attr != null)
                        {
                            attr.Delete();
                            Log.Info($"Cleanup delete Attribute:{attrName} → OK");
                            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   Eliminado: Attribute:{attrName}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"Cleanup error al eliminar Attribute:{attrName}: {ex.Message}");
                    }
                }

                // ColorPalette creado por add_theme_color (no está en All; el Theme ya cayó arriba)
                try
                {
                    var palTool = _registry.Get("delete_object");
                    palTool?.Execute(_session, new Dictionary<string, object>
                    {
                        { "objectName", GxTestObjects.Prefix + "ThemePalette" },
                        { "objectType", "ColorPalette" },
                        { "confirm",    true }
                    });
                }
                catch (Exception ex) { Log.Warn($"Cleanup ColorPalette: {ex.Message}"); }

                // Data Store de prueba (environment-level, no está en GxTestObjects.All)
                CleanupDataStore();

                Log.Info("=== CLEANUP completado ===");
            }
            catch (Exception ex)
            {
                Log.Error("Error en RunCleanup.", ex);
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] Error en cleanup: {ex.Message}");
            }
        }

        // Elimina el Data Store de prueba del environment. Un Data Store es una DataStoreCategory
        // (KBObject); se borra con Category.Delete(). No tocar el datastore Default.
        private void CleanupDataStore()
        {
            try
            {
                var kb       = Artech.Architecture.UI.Framework.Services.UIServices.KB?.CurrentKB;
                var gxModel  = kb?.DesignModel?.Environment?.TargetModel?.GetAs<Artech.Genexus.Common.GxModel>();
                var envModel = gxModel?.Model;
                if (envModel == null) return;

                var dsPart = envModel.Parts.Get<Artech.Genexus.Common.ModelParts.DataStoresPart>();
                var ds     = dsPart?.GetDataStore(GxTestObjects.DataStoreName);
#if GX16
                if (ds?.DataStoreCategory == null) return;

                if (ds.DataStoreCategory.IsDefault)
                {
                    Log.Warn($"Cleanup datastore '{GxTestObjects.DataStoreName}': es el Default, no se borra.");
                    return;
                }

                ds.DataStoreCategory.Delete();
#else
                if (ds?.Category == null) return;

                if (ds.Category.IsDefault)
                {
                    Log.Warn($"Cleanup datastore '{GxTestObjects.DataStoreName}': es el Default, no se borra.");
                    return;
                }

                ds.Category.Delete();
#endif
                Log.Info($"Cleanup datastore '{GxTestObjects.DataStoreName}' → OK");
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   Eliminado: DataStore:{GxTestObjects.DataStoreName}");
            }
            catch (Exception ex)
            {
                Log.Warn($"Cleanup error al eliminar DataStore '{GxTestObjects.DataStoreName}': {ex.Message}");
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   No se pudo eliminar DataStore: {ex.Message}");
            }
        }

        /// <summary>
        /// Borra los objetos del importador (DSO_*, *_Home + master/sidebar) para reimportar otra
        /// plantilla. Lo usa el botón "borrar" del panel.
        /// </summary>
        public void CleanupImported(bool includeMaster = true)
        {
            var tool = _registry.Get("cleanup_design");
            if (tool == null) { OnLog?.Invoke("cleanup_design no registrada."); return; }
            try
            {
                var res = tool.Execute(_session, new Dictionary<string, object> { { "includeMaster", includeMaster }, { "confirm", true } });
                OnLog?.Invoke(res.Success ? $"   → cleanup_design: {res.Data}" : $"   → cleanup_design ERROR: {res.Error}");
            }
            catch (Exception ex) { OnLog?.Invoke($"cleanup_design excepción: {ex.Message}"); Log.Error("CleanupImported", ex); }
        }

        /// <summary>
        /// Vuelca el Data de una tool individual a archivos fijos para inspección externa
        /// (ej. get_part_content sobre 'home' → el source del WebForm). Escribe en la carpeta del
        /// plugin y en %TEMP%, sobreescribiendo en cada run.
        /// </summary>
        private void DumpSingleResultToFile(ToolOperation op, object data)
        {
            try
            {
                var header = $"# Dump SINGLE {op.ToolName}  ({(op.Args != null ? FormatPrueba(op.Args) : "")})\n" +
                             $"# {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n\n";
                // JSON indentado: serializa objetos anidados (tokens/steps/notes) en vez de ToString
                // (que solo muestra el nombre del tipo). Así el dump es legible para diagnóstico.
                string content;
                try { content = Newtonsoft.Json.JsonConvert.SerializeObject(data, Newtonsoft.Json.Formatting.Indented); }
                catch { content = data?.ToString() ?? "(null)"; }
                var body = header + content;
                var targets = new System.Collections.Generic.List<string>();
                var pluginDir = System.IO.Path.GetDirectoryName(typeof(GxTestExecutor).Assembly.Location);
                if (!string.IsNullOrEmpty(pluginDir))
                    targets.Add(System.IO.Path.Combine(pluginDir, "gxbrain_dump.md"));
                targets.Add(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gxbrain_dump.md"));
                foreach (var path in targets)
                {
                    try { System.IO.File.WriteAllText(path, body); OnLog?.Invoke($"   → Dump escrito en: {path}"); }
                    catch (Exception exW) { Log.Warn($"No se pudo escribir dump en '{path}': {exW.Message}"); }
                }
            }
            catch (Exception ex) { Log.Warn($"DumpSingleResultToFile falló: {ex.Message}"); }
        }

        public void CleanupComplex()
        {
            Log.Info("=== CLEANUP COMPLEX ===");
            try
            {
                foreach (var obj in GxTestObjects.Complex.AsEnumerable().Reverse())
                {
                    try
                    {
                        var tool = _registry.Get("delete_object");
                        if (tool == null) continue;
                        var result = tool.Execute(_session, new Dictionary<string, object>
                        {
                            { "objectName", obj.Name },
                            { "objectType", obj.Type },
                            { "confirm",    true }
                        });
                        Log.Info($"CleanupComplex delete {obj.Type}:{obj.Name} → {(result.Success ? "OK" : result.Error)}");
                        if (result.Success)
                            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   Eliminado complex: {obj.Type}:{obj.Name}");
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"CleanupComplex error al eliminar {obj.Type}:{obj.Name}: {ex.Message}");
                    }
                }

                // Eliminar atributos globales derivados de Transactions complejas
                // (GeneXus crea automáticamente {TransactionName}Id al crear Transaction)
                var model = Artech.Architecture.UI.Framework.Services.UIServices.KB?.CurrentKB?.DesignModel;
                if (model != null)
                {
                    var transactionAttrs = GxTestObjects.Complex
                        .Where(o => o.Type == "Transaction")
                        .Select(o => o.Name + "Id")
                        .ToList();

                    foreach (var attrName in transactionAttrs)
                    {
                        try
                        {
                            var attr = Artech.Genexus.Common.Objects.Attribute.GetAll(model)
                                .FirstOrDefault(a => string.Equals(a.Name, attrName,
                                    System.StringComparison.OrdinalIgnoreCase));
                            if (attr != null)
                            {
                                attr.Delete();
                                Log.Info($"CleanupComplex delete Attribute:{attrName} → OK");
                                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}]   Eliminado: Attribute:{attrName}");
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Warn($"CleanupComplex error al eliminar Attribute:{attrName}: {ex.Message}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("Error en CleanupComplex.", ex);
                OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] Error en cleanup complex: {ex.Message}");
            }
        }

    }
}
