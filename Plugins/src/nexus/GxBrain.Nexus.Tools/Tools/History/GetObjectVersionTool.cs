using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using Artech.Architecture.UI.Framework.Services;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using Artech.Udm.Architecture.Common.Loaders;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.History
{
    public class GetObjectVersionTool : KbToolBase
    {
        public override string Name => "get_object_version";

        public override string Description =>
            "Obtiene el contenido de una versión específica de un objeto GeneXus. " +
            "versionId = EntityVersionId (el ID que muestra get_object_history).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto GeneXus."),
            Optional("objectType", "string", "Tipo del objeto (Transaction, WebPanel, Procedure, etc.). Si se omite, se auto-detecta.", null),
            Required("versionId", "integer", "EntityVersionId de la versión a recuperar (del historial de get_object_history).")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string objectName = GetString(parameters, "objectName");
            string objectType = GetString(parameters, "objectType");
            int    versionId  = GetInt(parameters, "versionId");

            Log.Info($"[Version] get_object_version: objeto='{objectName}' tipo='{objectType}' versionId={versionId}");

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
            if (string.IsNullOrWhiteSpace(objectType))
                objectType = obj.TypeDescriptor?.Name ?? obj.Type.ToString();

            var kbPath  = session.KbPath ?? kb.Location ?? string.Empty;
            var objGuid = obj.Guid.ToString();
            Log.Info($"[Version] KBObject encontrado. Guid='{objGuid}' tipo='{objectType}'");

            // Obtener objeto histórico vía SDK — fuente primaria del contenido
            var historicObj = model.Objects.GetVersion(obj.Key, versionId);
            if (historicObj == null)
                return ToolResult.Fail(
                    $"No se encontró la versión {versionId} del objeto '{objectName}'. " +
                    "Verifique el versionId con get_object_history.");

            string content     = ExtractObjectContent(historicObj);
            string contentType = DetermineContentType(historicObj);
            Log.Info($"[Version] Versión {versionId} obtenida. ContentType={contentType} Len={content.Length}");

            // Metadatos de historial UDM (best-effort: no bloquea si falla)
            string author = null, timestamp = null, operation = null;
            try
            {
                var udmEntityLoader = Loaders.UdmEntityLoader;
                var udmEntity = udmEntityLoader?.GetByKB_EntityGuid(kbPath, objGuid);
                if (udmEntity != null)
                {
                    var histLoader = Loaders.ModelEntityHistoryLoader;
                    var historyEntry = histLoader?.GetByKB(kbPath)
                        .Where(h => h.UdmEntityKey.Id == udmEntity.Key.Id
                                 && h.UdmEntityKey.EntityTypeId == udmEntity.Key.EntityTypeId
                                 && h.EntityVersionId == versionId)
                        .FirstOrDefault();
                    if (historyEntry != null)
                    {
                        author    = historyEntry.HistoryUserId.ToString();
                        timestamp = historyEntry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
                        operation = historyEntry.Operation.ToString();
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[Version] No se pudieron cargar metadatos UDM: {ex.Message}");
            }

            var versionMeta = LoadVersionMeta(session.ConnectionString, versionId);

            string note = null;
            if (string.IsNullOrEmpty(content))
            {
                note = contentType == "none"
                    ? "Este tipo de objeto no tiene partes de código (sin ProcedurePart/EventsPart/RulesPart)."
                    : "Versión encontrada pero sin código fuente. Si operation es 'Insert', el objeto fue creado sin código en esa versión.";
            }

            return ToolResult.Ok(new
            {
                objectName  = objectName,
                objectType  = objectType,
                objectGuid  = objGuid,
                versionId   = versionId,
                author,
                timestamp,
                operation,
                comment     = versionMeta?.Comment ?? string.Empty,
                content,
                contentType,
                note
            });
        }

        private static string ExtractObjectContent(Artech.Architecture.Common.Objects.KBObject obj)
        {
            if (obj is DataProvider dp)
                return dp.DataProviderSource?.Source ?? string.Empty;

            var sourcePart = obj.Parts.Get<ProcedurePart>();
            if (sourcePart != null) return sourcePart.Source ?? string.Empty;

            var eventsPart = obj.Parts.Get<EventsPart>();
            if (eventsPart != null && !string.IsNullOrWhiteSpace(eventsPart.Source))
                return eventsPart.Source;

            var rulesPart = obj.Parts.Get<RulesPart>();
            if (rulesPart != null) return rulesPart.Source ?? string.Empty;

            return string.Empty;
        }

        private static string DetermineContentType(Artech.Architecture.Common.Objects.KBObject obj)
        {
            if (obj is DataProvider) return "source";
            if (obj.Parts.Get<ProcedurePart>() != null) return "source";
            if (obj.Parts.Get<EventsPart>() != null) return "events";
            if (obj.Parts.Get<RulesPart>() != null) return "rules";
            return "none";
        }

        private VersionMeta LoadVersionMeta(string connectionString, int versionId)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                return null;
            try
            {
                using (var conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText =
                            $"SELECT [EntityVersionName], [EntityVersionComment] " +
                            $"FROM [EntityVersion] WITH (NOLOCK) " +
                            $"WHERE [EntityVersionId] = @versionId";
                        var p = cmd.CreateParameter();
                        p.ParameterName = "@versionId";
                        p.Value = versionId;
                        cmd.Parameters.Add(p);

                        using (var reader = cmd.ExecuteReader())
                        {
                            if (reader.Read())
                            {
                                string name    = reader.IsDBNull(0) ? null : reader.GetString(0);
                                string comment = reader.IsDBNull(1) ? null : reader.GetString(1);
                                return new VersionMeta(name?.Trim(), comment?.Trim());
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[Version] No se pudo cargar metadatos: {ex.Message}");
            }
            return null;
        }

        private sealed class VersionMeta
        {
            public string Name    { get; }
            public string Comment { get; }
            public VersionMeta(string name, string comment) { Name = name; Comment = comment; }
        }
    }
}