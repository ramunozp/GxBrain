namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>Cuándo un atributo puede ser autonumérico (propiedad AUTONUMBER del atributo).</summary>
    public static class AutonumberRule
    {
        public const string PropertyName = "AUTONUMBER";

        /// <summary>null si se puede poner autonumeración; si no, el motivo.</summary>
        public static string Check(string attributeName, bool isKey, bool isNumeric, int decimals)
        {
            if (!isKey)
                return $"autonumber=true solo aplica a atributos clave: '{attributeName}' no es parte de la clave primaria (usa isPrimaryKey=true).";
            if (!isNumeric || decimals > 0)
                return $"autonumber=true solo aplica a atributos Numeric sin decimales: '{attributeName}' no lo es.";
            return null;
        }
    }
}
