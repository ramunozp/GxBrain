namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>
    /// Qué cambios pidió el LLM en update_variable. Lógica pura (sin SDK) para poder probarla sin el IDE.
    /// </summary>
    public sealed class UpdateVariableChangeSet
    {
        public bool ChangesType        { get; private set; }
        public bool ChangesLength      { get; private set; }
        public bool ChangesDecimals    { get; private set; }
        public bool ChangesDescription { get; private set; }

        public bool HasAnyChange => ChangesType || ChangesLength || ChangesDecimals || ChangesDescription;

        public const string NoChangesError =
            "update_variable requiere al menos un cambio: 'description', 'dataType', 'length' o 'decimals'.";

        public static UpdateVariableChangeSet From(string dataType, int length, int decimals, string description)
        {
            return new UpdateVariableChangeSet
            {
                ChangesType        = !string.IsNullOrWhiteSpace(dataType),
                ChangesLength      = length > 0,
                ChangesDecimals    = decimals > 0,
                ChangesDescription = !string.IsNullOrWhiteSpace(description)
            };
        }
    }
}
