namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>Almacén seguro de la sesión de GitHub (una sola por usuario de Windows, independiente de la KB).</summary>
    public interface ILoginStore
    {
        /// <summary>Devuelve la sesión guardada o null si no hay (o no se pudo leer).</summary>
        StoredLogin Load();

        void Save(StoredLogin login);

        /// <summary>Borra la sesión guardada. No falla si no existía.</summary>
        void Delete();
    }
}
