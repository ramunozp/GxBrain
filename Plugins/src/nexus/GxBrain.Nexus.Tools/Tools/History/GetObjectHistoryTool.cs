using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using Artech.Architecture.UI.Framework.Services;
using Artech.Udm.Architecture.Common.Loaders;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Tools.Tools.History
{
    public class GetObjectHistoryTool : KbToolBase
    {
        public override string Name => "get_object_history";

        public override string Description =>
            "Obtiene el historial de cambios nativos de GeneXus para un objeto KB. " +
            "Muestra quién lo modificó, cuándo y qué operación (Insert/Update/Delete). " +
            "Requiere que GeneXus tenga historial habilitado para la KB.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto GeneXus."),
            Optional("objectType", "string", "Tipo del objeto GeneXus (Transaction, WebPanel, Procedure, etc.). Si se omite, GxBrain lo detecta automáticamente buscando el objeto por nombre.", null),
            Optional("max_results", "integer", "Máximo de entradas de historial a retornar.", 20)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string objectName = GetString(parameters, "objectName");
            string objectType = GetString(parameters, "objectType");
            int    maxResults = GetInt(parameters, "max_results", 20);

            Log.Info($"[History] get_object_history: objeto='{objectName}' tipo='{objectType}'");

            // 1. Modelo y objeto KB
            var kb = UIServices.KB?.CurrentKB;
            if (kb == null)
                return ToolResult.Fail("No hay KB abierta en GeneXus.");

            var model = kb.DesignModel;
            if (model == null)
                return ToolResult.Fail("DesignModel no disponible.");

            var obj = FindObject(model, objectName, objectType);
            if (obj == null)
            {
                var typeHint = string.IsNullOrWhiteSpace(objectType) ? string.Empty : $" ({objectType})";
                return ToolResult.Fail($"Objeto '{objectName}'{typeHint} no encontrado en la KB.");
            }

            // Si objectType no fue provisto, detectarlo del objeto encontrado
            if (string.IsNullOrWhiteSpace(objectType))
                objectType = obj.TypeDescriptor?.Name ?? obj.Type.ToString();

            var kbPath  = session.KbPath ?? kb.Location ?? string.Empty;
            var objGuid = obj.Guid.ToString();
            Log.Info($"[History] KBObject encontrado. Guid='{objGuid}' kbPath='{kbPath}'");

            // 2. Obtener UdmEntity desde el GUID del KBObject
            //    GetByKB_EntityGuid(kB, entityGuid) — verificado en binarios
            var udmEntityLoader = Loaders.UdmEntityLoader;
            if (udmEntityLoader == null)
                return ToolResult.Fail("Loaders.UdmEntityLoader no disponible. El loader UDM de historial no está accesible en este contexto.");

            var udmEntity = udmEntityLoader.GetByKB_EntityGuid(kbPath, objGuid);
            if (udmEntity == null)
            {
                Log.Warn($"[History] UdmEntity no encontrada para GUID='{objGuid}'. " +
                         "El objeto puede no tener historial en el UDM.");
                return ToolResult.Ok(new
                {
                    objectName   = objectName,
                    objectType   = objectType,
                    objectGuid   = objGuid,
                    historyCount = 0,
                    note         = "UdmEntity no encontrada para este objeto. " +
                                   "Es posible que el objeto no tenga historial registrado o que el GUID no coincida con el entityGuid UDM."
                });
            }

            var udmEntityKey = udmEntity.Key;
            Log.Info($"[History] UdmEntity ok. Key.Id={udmEntityKey.Id} Key.EntityTypeId={udmEntityKey.EntityTypeId}");

            // 3. Obtener historial para este objeto
            //    GetByKB retorna todo el historial de la KB → filtramos por UdmEntityKey
            //    (En producción usar GetByUdmModelUdmEntity para mayor eficiencia)
            var histLoader = Loaders.ModelEntityHistoryLoader;
            if (histLoader == null)
                return ToolResult.Fail("Loaders.ModelEntityHistoryLoader no disponible.");

            Log.Info($"[History] Cargando historial para KB='{kbPath}'...");
            try
            {
                var matching = histLoader.GetByKB(kbPath)
                    .Where(h => h.UdmEntityKey.Id == udmEntityKey.Id
                             && h.UdmEntityKey.EntityTypeId == udmEntityKey.EntityTypeId)
                    .OrderByDescending(h => h.Timestamp);
                var rawEntries = ListCut.Take(matching, maxResults, out int total);

                var versionIds = rawEntries
                    .Select(h => h.EntityVersionId)
                    .Distinct()
                    .ToList();
                var versionCache = LoadEntityVersions(session.ConnectionString, versionIds);

                var entries = rawEntries.Select(h =>
                    {
                        versionCache.TryGetValue(h.EntityVersionId, out var ver);
                        return new
                        {
                            timestamp       = h.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"),
                            operation       = h.Operation.ToString(),
                            userId          = h.HistoryUserId,
                            source          = string.IsNullOrWhiteSpace(h.HistoryOperationSource)
                                                  ? "(sin fuente)"
                                                  : h.HistoryOperationSource,
                            entryId         = h.HistoryEntryId,
                            versionId       = h.EntityVersionId,
                            versionName     = ver?.Name,
                            versionComment  = ver?.Comment
                        };
                    })
                    .ToList();

                Log.Info($"[History] Historial encontrado: {entries.Count} entrada(s).");

                bool truncated = total > entries.Count;
                return ToolResult.Ok(new ObjectHistoryResult
                {
                    objectName   = objectName,
                    objectType   = objectType,
                    objectGuid   = objGuid,
                    historyCount = entries.Count,
                    history      = entries,
                    total        = total,
                    truncated    = truncated,
                    message      = truncated ? ListCut.Message(entries.Count, total, "max_results") : null
                });
            }
            catch (Exception ex)
            {
                Log.Error("[History] Error cargando historial.", ex);
                throw;
            }
        }

        private Dictionary<int, EntityVersionInfo> LoadEntityVersions(string connectionString, List<int> versionIds)
        {
            var result = new Dictionary<int, EntityVersionInfo>();
            if (string.IsNullOrWhiteSpace(connectionString) || versionIds.Count == 0)
                return result;
            try
            {
                var ids = string.Join(",", versionIds);
                using (var conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText =
                            $"SELECT [EntityVersionId], [EntityVersionName], [EntityVersionComment] " +
                            $"FROM [EntityVersion] WITH (NOLOCK) " +
                            $"WHERE [EntityVersionId] IN ({ids})";
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                int id      = reader.GetInt32(0);
                                string name = reader.IsDBNull(1) ? null : reader.GetString(1);
                                string cmt  = reader.IsDBNull(2) ? null : reader.GetString(2);
                                result[id] = new EntityVersionInfo(name, cmt);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[History] No se pudieron cargar EntityVersions: {ex.Message}");
            }
            return result;
        }

        private sealed class EntityVersionInfo
        {
            public string Name    { get; }
            public string Comment { get; }
            public EntityVersionInfo(string name, string comment)
            {
                Name    = string.IsNullOrWhiteSpace(name)    ? null : name.Trim();
                Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
            }
        }
    }
}
