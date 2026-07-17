using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.RecycleBin
{
    public class EmptyRecycleBinTool : KbToolBase
    {
        private readonly IRecycleBinRepository _recycleBin;

        public EmptyRecycleBinTool(IRecycleBinRepository recycleBin)
        {
            _recycleBin = recycleBin ?? throw new ArgumentNullException(nameof(recycleBin));
        }

        public override string Name => "empty_recycle_bin";
        public override bool IsReadOnly => false;
        public override string Description =>
            "Vacía la papelera de reciclaje de la KB actual. " +
            "Los objetos eliminados ya no podrán restaurarse después de esta operación.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("confirm", "boolean",
                "Debe ser true para confirmar. false retorna error de seguridad.")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            bool confirm = GetBool(parameters, "confirm");
            if (!confirm)
                return ToolResult.Fail(
                    "Vaciado no confirmado. Pasar confirm=true para proceder. " +
                    "Esta operación es irreversible.");

            Log.Info($"[Sesión {session.SessionId}] empty_recycle_bin KB='{session.KbPath}'.");
            try
            {
                int deleted = _recycleBin.Empty(session.KbPath);
                Log.Info($"Papelera vaciada: {deleted} entradas eliminadas.");
                return ToolResult.Ok(new { deletedCount = deleted });
            }
            catch (Exception ex)
            {
                Log.Error("Error en empty_recycle_bin.", ex);
                throw;
            }
        }
    }
}
