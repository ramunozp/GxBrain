using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.LoginTools
{
    /// <summary>Quién está logueado: login, nombre, avatar y si la sesión se validó online.</summary>
    public class GxBrainWhoAmITool : KbToolBase
    {
        private readonly ILoginService _login;

        public GxBrainWhoAmITool(ILoginService login)
        {
            _login = login ?? throw new ArgumentNullException(nameof(login));
        }

        public override string Name => LoginToolNames.WhoAmI;

        public override string Description =>
            "Devuelve la cuenta de GitHub con la que está iniciada la sesión de GxBrain: login, nombre, avatarUrl y " +
            "si la sesión se validó con GitHub (validatedOnline=true) o es la guardada sin conexión (false).";

        public override IReadOnlyList<ToolParameter> Parameters => Params();

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> parameters)
        {
            // Si la sesión aún no se confirmó con GitHub, se reintenta ahora (sin internet no cambia nada).
            if (_login.IsLoggedIn && !_login.Current.ValidatedOnline)
                _login.ValidateNow();

            var s = _login.Current;
            if (s.State != LoginState.LoggedIn)
                return ToolResult.Fail(LoginToolNames.RequiredMessage);

            return ToolResult.Ok(new
            {
                login = s.Login,
                name = s.Name,
                avatarUrl = s.AvatarUrl,
                validatedOnline = s.ValidatedOnline,
                source = s.ValidatedOnline ? "validada con GitHub" : "sesión guardada (sin conexión a GitHub)"
            });
        }
    }
}
