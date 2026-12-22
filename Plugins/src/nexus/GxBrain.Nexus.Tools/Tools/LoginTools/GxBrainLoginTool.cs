using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.LoginTools
{
    /// <summary>Inicia el login con GitHub (device flow) o informa que ya hay sesión.</summary>
    public class GxBrainLoginTool : KbToolBase
    {
        private readonly ILoginService _login;

        public GxBrainLoginTool(ILoginService login)
        {
            _login = login ?? throw new ArgumentNullException(nameof(login));
        }

        public override string Name => LoginToolNames.Login;

        public override string Description =>
            "Inicia sesión en GxBrain con tu cuenta de GitHub. Si ya hay sesión, devuelve el usuario. " +
            "Si no, devuelve un userCode y una verificationUri: abre la URL en el navegador, ingresa el código " +
            "y luego llama a gxbrain_login_status. Las demás tools de GxBrain no funcionan hasta iniciar sesión. " +
            GxBrain.Nexus.Tools.Login.UsadoPorConfig.Aviso;

        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> parameters)
        {
            var snap = _login.StartLogin();
            if (snap.State == LoginState.NotLoggedIn && !string.IsNullOrEmpty(snap.LastFailure))
                return ToolResult.Fail(snap.LastFailure);
            return ToolResult.Ok(LoginStatusFormatter.ToResult(snap));
        }
    }
}
