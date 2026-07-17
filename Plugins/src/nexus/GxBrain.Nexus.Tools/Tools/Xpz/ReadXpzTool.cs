using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Xpz
{
    public class ReadXpzTool : KbToolBase
    {
        public override string Name => "read_xpz";

        public override string Description =>
            "Lee un archivo XPZ y retorna la lista de objetos GeneXus que contiene, " +
            "con su nombre y tipo. No importa ni modifica la KB.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("filePath", "string", "Ruta absoluta del archivo .xpz a leer")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string filePath = GetString(parameters, "filePath");

            Log.Info($"[Sesión {session.SessionId}] read_xpz: '{filePath}'.");

            if (!File.Exists(filePath))
                return ToolResult.Fail($"Archivo no encontrado: '{filePath}'.");

            if (!filePath.EndsWith(".xpz", StringComparison.OrdinalIgnoreCase))
                return ToolResult.Fail("El archivo debe tener extensión .xpz.");

            try
            {
                var objects = XpzFileReader.ReadObjects(filePath);
                return ToolResult.Ok(new
                {
                    totalCount = objects.Count,
                    objects = objects.Select(o => new { o.Name, o.Type }).ToList()
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en read_xpz '{filePath}'.", ex);
                throw;
            }
        }
    }
}
