namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>Configuración del registro público "Usado por".</summary>
    public static class UsadoPorConfig
    {
        /// <summary>
        /// URL completa del Worker desplegado, terminada en /registrar
        /// (p. ej. "https://gxbrain-usado-por.TU-SUBDOMINIO.workers.dev/registrar"). Vacía = desactivado.
        /// </summary>
        public const string ServiceUrl = "https://gxbrain-usado-por.gxbrain.workers.dev/registrar";

        /// <summary>Aviso que se muestra al usuario al iniciar sesión.</summary>
        public const string Aviso = "Al iniciar sesión, tu usuario de GitHub aparece en la lista pública de usuarios de GxBrain.";
    }
}
