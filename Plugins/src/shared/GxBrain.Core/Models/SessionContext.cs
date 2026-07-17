using System;

namespace GxBrain.Core.Models
{
    public class SessionContext
    {
        public string SessionId { get; }
        public string KbPath { get; }
        public string ConnectionString { get; }
        public DateTime CreatedAt { get; }

        // TargetPath del environment activo. Null cuando se corre fuera del IDE de GeneXus.
        public string EnvironmentPath { get; }

        public SessionContext(string kbPath, string connectionString,
            string environmentPath = null)
        {
            SessionId        = Guid.NewGuid().ToString("N");
            KbPath           = kbPath;
            ConnectionString = connectionString;
            CreatedAt        = DateTime.UtcNow;
            EnvironmentPath  = environmentPath;
        }

        // Constructor para restaurar una sesión persistida (sessionId conocido desde DB).
        public SessionContext(string sessionId, string kbPath, string connectionString,
            string environmentPath = null)
        {
            SessionId        = sessionId ?? Guid.NewGuid().ToString("N");
            KbPath           = kbPath;
            ConnectionString = connectionString;
            CreatedAt        = DateTime.UtcNow;
            EnvironmentPath  = environmentPath;
        }
    }
}
