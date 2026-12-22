namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>Sesión de GitHub tal como se guarda: token + datos de perfil para mostrar sin conexión.</summary>
    public sealed class StoredLogin
    {
        public string Token { get; set; }
        public string Login { get; set; }
        public string Name { get; set; }
        public string AvatarUrl { get; set; }
        public long UserId { get; set; }
    }
}
