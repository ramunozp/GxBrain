using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.RecycleBin
{
    public class ListRecycleBinTool : KbToolBase
    {
        private readonly IRecycleBinRepository _recycleBin;

        public ListRecycleBinTool(IRecycleBinRepository recycleBin)
        {
            _recycleBin = recycleBin ?? throw new ArgumentNullException(nameof(recycleBin));
        }

        public override string Name => "list_recycle_bin";
        public override string Description =>
            "Lista los objetos en la papelera de reciclaje de la KB actual. " +
            "Solo muestra objetos no restaurados, ordenados por fecha de eliminación.";

        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            Log.Info($"[Sesión {session.SessionId}] list_recycle_bin KB='{session.KbPath}'.");
            try
            {
                var entries = _recycleBin.List(session.KbPath);
                return ToolResult.Ok(new
                {
                    count = entries.Count,
                    items = entries.Select(e => new
                    {
                        e.Id,
                        e.ObjectName,
                        e.ObjectType,
                        deletedAt = e.DeletedAt.ToString("yyyy-MM-dd HH:mm:ss")
                    }).ToList()
                });
            }
            catch (Exception ex)
            {
                Log.Error("Error en list_recycle_bin.", ex);
                throw;
            }
        }
    }
}
