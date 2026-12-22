using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.LoginTools
{
    /// <summary>Cierra la sesión de GitHub y borra la credencial guardada.</summary>
    public class GxBrainLogoutTool : KbToolBase
    {
        private readonly ILoginService _login;

        public GxBrainLogoutTool(ILoginService login)
        {
            _login = login ?? throw new ArgumentNullException(nameof(login));
        }

        public override string Name => LoginToolNames.Logout;

        public override string Description =>
            "Cierra la sesión de GitHub de GxBrain y borra la credencial guardada. Después hay que volver a llamar a gxbrain_login.";

        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> parameters)
        {
            _login.Logout();
            return ToolResult.Ok(new { status = "logged_out", message = "Sesión cerrada." });
        }
    }
}
