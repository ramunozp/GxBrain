using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.UI.Framework.Objects;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Extensions;

namespace GxBrain.Nexus.Tools.Tools.Ide
{
    public class ListOpenObjectsTool : KbToolBase
    {
        public override string Name => "list_open_objects";

        public override string Description =>
            "Lista los objetos actualmente abiertos en el IDE de GeneXus. " +
            "Retorna nombre, tipo y si está modificado (dirty) para cada objeto abierto.";

        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            Log.Info($"[Sesión {session.SessionId}] Listando objetos abiertos en IDE.");
            try
            {
                var docManager = UIServices.DocumentManager;
                if (docManager == null)
                    return ToolResult.Fail("DocumentManager no disponible. ¿Hay un IDE de GeneXus activo?");

                var opened = docManager.OpenedDocuments()?.ToList();
                if (opened == null || opened.Count == 0)
                    return ToolResult.Ok(new { count = 0, objects = new object[0] });

                var result = opened.Select(obj =>
                {
                    IGxDocument doc;
                    bool dirty = docManager.IsOpenDocument(obj, out doc) && doc != null && doc.Dirty;
                    return new
                    {
                        name     = obj.Name,
                        type     = obj.GetTypeName(),
                        dirty
                    };
                }).ToList();

                return ToolResult.Ok(new { count = result.Count, objects = result });
            }
            catch (Exception ex)
            {
                Log.Error("Error en list_open_objects.", ex);
                throw;
            }
        }
    }
}
