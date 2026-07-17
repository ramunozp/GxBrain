using System;
using System.Data.SqlClient;
using GxBrain.Logging;

namespace GxBrain.Memory.SqlServer
{
    internal class DbConnectionFactory
    {
        private static readonly GxLogger Log = GxLogger.For<DbConnectionFactory>();

        private readonly string _connectionString;

        public DbConnectionFactory(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentException("La cadena de conexión no puede estar vacía.", nameof(connectionString));

            _connectionString = connectionString;
        }

        public SqlConnection CreateConnection()
        {
            try
            {
                Log.Debug("Creando conexión SQL Server.");
                return new SqlConnection(_connectionString);
            }
            catch (Exception ex)
            {
                Log.Error("Error al crear la conexión SQL Server.", ex);
                throw;
            }
        }
    }
}
