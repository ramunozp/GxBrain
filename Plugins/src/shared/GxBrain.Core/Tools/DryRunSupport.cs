namespace GxBrain.Core.Tools
{
    /// <summary>Tools internas de apoyo al DryRun (ocultas al modelo; las implementa Nexus.Tools).</summary>
    public static class DryRunSupport
    {
        /// <summary>Construye el objeto en memoria y lo valida sin guardar el objeto; solo graba (y borra al final) los atributos nuevos con nombre temporal, que el form por defecto necesita con Id propio.</summary>
        public const string ValidateInMemory = "validate_in_memory";

        /// <summary>Graba atributos temporales que comparten varios objetos del plan; Data = nombre real → temporal de los creados.</summary>
        public const string CreateTempAttributes = "create_temp_attributes";

        /// <summary>Borra varios temporales en una sola llamada del SDK.</summary>
        public const string DeleteTemporaries = "delete_temporaries";

        /// <summary>Devuelve en Data un IDisposable que abarca una operación por lotes del SDK.</summary>
        public const string BatchScope = "batch_scope";
    }

    /// <summary>Resultado de validate_in_memory.</summary>
    public sealed class InMemoryValidationResult
    {
        public const string Valid = "valido";
        public const string Rejected = "rechazado";
        public const string Unsupported = "no-soportado";

        public string Status { get; set; }
        /// <summary>Por qué no se pudo validar en memoria (Status = no-soportado).</summary>
        public string Reason { get; set; }
        /// <summary>Error con el mismo formato que el camino con temporales (Status = rechazado).</summary>
        public string Error { get; set; }
        /// <summary>El rechazo no depende del objeto armado: no hace falta confirmarlo con temporales.</summary>
        public bool Conclusive { get; set; }
    }

    /// <summary>Atributo temporal a grabar.</summary>
    public sealed class TemporaryAttributeSpec
    {
        public string Name { get; set; }
        public string TempName { get; set; }
        public string DataType { get; set; }
        public int Length { get; set; }
        public int Decimals { get; set; }
        public bool? Autonumber { get; set; }
        public bool IsKey { get; set; }
        public string Description { get; set; }
    }

    /// <summary>Objeto temporal a borrar.</summary>
    public sealed class TemporaryRef
    {
        public string Name { get; set; }
        public string Type { get; set; }
    }
}
