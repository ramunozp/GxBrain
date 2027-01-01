using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.UI.Framework.Services;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Entities;
using Artech.Genexus.Common.ModelParts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxProps = Artech.Genexus.Common.Properties;

namespace GxBrain.Nexus.Tools.Tools.Crud
{
    /// <summary>
    /// Crea (o actualiza) un Data Store MySQL en el environment activo de la KB.
    /// API real de GeneXus 18.15.13 (verificada por reflexión):
    ///   - Los datastores viven en el modelo del ENVIRONMENT (GxModel), no en el DesignModel.
    ///   - Un "Data Store" del IDE es una DataStoreCategory (KBObject). Persiste con category.Save().
    ///   - La conexión se setea con category.SetPropertyValue() usando claves de Properties.DS_MYSQL
    ///     (CS_SERVER, CS_DBNAME, USER_ID, USER_PASSWORD, DBMS_PORT, MYSQL_VERSION, COMMENT_ON).
    ///   - GxDataStore solo expone Dbms/Category — NO tiene SetPropertyValue.
    /// </summary>
    public class CreateDataStoreTool : KbToolBase
    {
        public override string Name => "create_datastore";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Crea o actualiza un Data Store MySQL en el environment activo, incluyendo conexión " +
            "(server, database, user, password, port), versión MySQL y 'Generate comment on statements'. " +
            "DBMS fijo en MySQL (DbmsType.MySQL).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("name",         "string",  "Nombre del Data Store"),
            Required("serverName",   "string",  "Host del servidor MySQL (ej: localhost)"),
            Required("databaseName", "string",  "Nombre de la base de datos"),
            Required("userId",       "string",  "Usuario MySQL"),
            Required("userPassword", "string",  "Password MySQL"),
            Optional("port",         "string",  "Puerto TCP/IP (ej: 3306)", null),
            Optional("mysqlVersion", "string",  "Versión MySQL: 4x, 5.0, 5.7, 8 (default 8)", "8",
                new List<string> { "4x", "5.0", "5.7", "8" }),
            Optional("generateComments", "boolean", "Generate comment on statements (default true)", true)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name     = GetString(parameters, "name");
            string server   = GetString(parameters, "serverName");
            string database = GetString(parameters, "databaseName");
            string user     = GetString(parameters, "userId");
            string pass     = GetString(parameters, "userPassword");
            string port     = GetString(parameters, "port", null);
            string version  = GetString(parameters, "mysqlVersion", "8");
            bool   genComm  = GetBool(parameters, "generateComments", true);

            Log.Info($"[Sesión {session.SessionId}] create_datastore '{name}' (MySQL {server}/{database}).");
            try
            {
                // Los Data Stores viven en el modelo del ENVIRONMENT activo (GxModel), no en el
                // DesignModel de la KB. AddDataStore sobre el DesignModel no se refleja en el IDE.
                var kb = UIServices.KB?.CurrentKB;
                if (kb == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var targetModel = kb.DesignModel?.Environment?.TargetModel;
                var gxModel     = targetModel?.GetAs<GxModel>();
                var envModel    = gxModel?.Model;
                if (envModel == null)
                    return ToolResult.Fail("No se pudo obtener el modelo del environment activo.");

                var dsPart = envModel.Parts.Get<DataStoresPart>();
                if (dsPart == null)
                    return ToolResult.Fail("No se pudo obtener DataStoresPart del environment.");

                // Get-or-create: si ya existe se actualiza su conexión (idempotente).
                var ds = dsPart.GetDataStore(name);
                bool created = ds == null;
                if (created)
                {
                    ds = dsPart.AddDataStore(name, (int)DbmsType.MySQL);
                    if (ds == null)
                        return ToolResult.Fail($"AddDataStore retornó null para '{name}'.");
                }
                ds.Dbms = (int)DbmsType.MySQL;

                // Las props de conexión (DS_MYSQL.*) viven en el PropertiesObject del GxDataStore
                // (ds.Properties), NO en la DataStoreCategory. El IDE las lee de ahí (GetPropertiesExtender)
                // y se persisten al serializar el GxDataStore dentro del Save de la categoría.
                var dsProps = ds.Properties;
                if (dsProps == null)
                    return ToolResult.Fail($"GxDataStore '{name}' sin PropertiesObject.");
                var previous = new Dictionary<string, object>();
                if (!created)
                    foreach (var key in new[]
                    {
                        GxProps.DS_MYSQL.ServerName, GxProps.DS_MYSQL.DatabaseName, GxProps.DS_MYSQL.UserId,
                        GxProps.DS_MYSQL.UserPassword, GxProps.DS_MYSQL.ServerTcpIpPort, GxProps.DS_MYSQL.MySQLVersion,
                        GxProps.DS_MYSQL.GenerateCommentOnStatements
                    })
                        previous[key] = dsProps.GetPropertyValue(key);

                dsProps.SetPropertyValue(GxProps.DS_MYSQL.ServerName,   server);
                dsProps.SetPropertyValue(GxProps.DS_MYSQL.DatabaseName, database);
                dsProps.SetPropertyValue(GxProps.DS_MYSQL.UserId,       user);
                dsProps.SetPropertyValue(GxProps.DS_MYSQL.UserPassword, pass);
                if (!string.IsNullOrWhiteSpace(port) && int.TryParse(port, out var portNum))
                    dsProps.SetPropertyValue(GxProps.DS_MYSQL.ServerTcpIpPort, portNum);
                // Estas dos NO son bool/enum-CLR: el property system guarda el STRING de la clase
                // *_Values (verificado por reflexión). bool/enum → (Unknown) en el IDE.
                dsProps.SetPropertyValue(GxProps.DS_MYSQL.MySQLVersion, MapMySqlVersion(version));
                dsProps.SetPropertyValue(GxProps.DS_MYSQL.GenerateCommentOnStatements,
                    genComm ? GxProps.DS_MYSQL.GenerateCommentOnStatements_Values.Yes
                            : GxProps.DS_MYSQL.GenerateCommentOnStatements_Values.No);

                // Notifica el cambio del datastore para que la part lo re-serialice al grabar.
                dsPart.OnSavingDataStoreChange();

                // Persistencia: category.Save() (KBObject) serializa el GxDataStore asociado.
#if GX16
                var category = ds.DataStoreCategory;
#else
                var category = ds.Category;
#endif
                if (category == null)
                    return ToolResult.Fail($"AddDataStore no asignó DataStoreCategory para '{name}'.");
                category.Save();

                var saved = envModel.Parts.Get<DataStoresPart>()?.GetDataStore(name);
                var diff = new ReadBackDiff().Note(saved?.Properties == null ? "el Data Store no quedó en el environment" : null);
                if (saved?.Properties != null)
                {
                    var read = saved.Properties;
                    diff.Add("DBMS", (int)DbmsType.MySQL, saved.Dbms)
                        .Add("serverName", server, read.GetPropertyValue(GxProps.DS_MYSQL.ServerName))
                        .Add("databaseName", database, read.GetPropertyValue(GxProps.DS_MYSQL.DatabaseName))
                        .Add("userId", user, read.GetPropertyValue(GxProps.DS_MYSQL.UserId))
                        .Add("userPassword", pass, read.GetPropertyValue(GxProps.DS_MYSQL.UserPassword), secret: true)
                        .Add("mysqlVersion", MapMySqlVersion(version), read.GetPropertyValue(GxProps.DS_MYSQL.MySQLVersion))
                        .Add("generateComments", genComm ? GxProps.DS_MYSQL.GenerateCommentOnStatements_Values.Yes
                                : GxProps.DS_MYSQL.GenerateCommentOnStatements_Values.No,
                            read.GetPropertyValue(GxProps.DS_MYSQL.GenerateCommentOnStatements));
                    if (!string.IsNullOrWhiteSpace(port) && int.TryParse(port, out var expectedPort))
                        diff.Add("port", expectedPort, read.GetPropertyValue(GxProps.DS_MYSQL.ServerTcpIpPort));
                }
                if (diff.Result != null)
                    // Uno nuevo no se quita: el SDK no expone RemoveDataStore.
                    return ReadBackFailed($"el Data Store '{name}'", diff.Result, created ? (Action)null : () =>
                    {
                        foreach (var kv in previous)
                            if (kv.Value != null) dsProps.SetPropertyValue(kv.Key, kv.Value);
                        dsPart.OnSavingDataStoreChange();
                        category.Save();
                    });

                int total = gxModel.DataStores?.Count() ?? -1;
                Log.Info($"Data Store '{name}' {(created ? "creado" : "actualizado")} y grabado (category.Save). " +
                         $"MySQL {server}/{database} user={user} ver={version} comments={genComm}. Total datastores: {total}.");

                return ToolResult.Ok(new
                {
                    name,
                    dbms         = "MySQL",
                    created,
                    serverName   = server,
                    databaseName = database,
                    userId       = user,
                    port,
                    mysqlVersion = version,
                    generateComments = genComm
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en create_datastore '{name}'. Intentado: serverName='{server}' databaseName='{database}' userId='{user}' port='{port}' mysqlVersion='{version}' generateComments={genComm}.", ex);
                return ToolResult.Fail(BuildSaveError($"crear el Data Store '{name}'", ex));
            }
        }

        // Mapea la versión (string amigable) al STRING de Properties.DS_MYSQL.MySQLVersion_Values
        // (valores reales: "4", "5", "5_7", "8"). El property system espera ese string, NO el enum.
        private static string MapMySqlVersion(string v)
        {
            switch ((v ?? "8").Trim().ToLowerInvariant())
            {
                case "4":
                case "4x":
                case "5.0":
                case "5":   return GxProps.DS_MYSQL.MySQLVersion_Values.V_4XTo502;  // "4"
                case "5.5":
                case "5.6": return GxProps.DS_MYSQL.MySQLVersion_Values.V_503To576; // "5"
                case "5.7": return GxProps.DS_MYSQL.MySQLVersion_Values.V_577To5723;// "5_7"
                default:    return GxProps.DS_MYSQL.MySQLVersion_Values.V_8XOrHigher;// "8"
            }
        }
    }
}
