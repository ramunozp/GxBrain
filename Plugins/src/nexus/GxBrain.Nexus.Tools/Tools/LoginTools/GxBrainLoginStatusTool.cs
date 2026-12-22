using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.LoginTools
{
    /// <summary>Estado del login: esperando autorización, con sesión, o expirado/fallido.</summary>
    public class GxBrainLoginStatusTool : KbToolBase
    {
        private readonly ILoginService _login;

        public GxBrainLoginStatusTool(ILoginService login)
        {
            _login = login ?? throw new ArgumentNullException(nameof(login));
        }

        public override string Name => LoginToolNames.LoginStatus;

        public override string Description =>
            "Devuelve el estado actual del login con GitHub: waiting_for_code (esperando que autorices el código), " +
            "logged_in (con tu usuario y nombre) o failed/not_logged_in (código vencido, acceso denegado o sin sesión).";

        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> parameters)
        {
            return ToolResult.Ok(LoginStatusFormatter.ToResult(_login.Current));
        }
    }
}
