namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Decide cuándo reinyectar la "ley compacta" para evitar la deriva del LLM en charlas largas.
    /// Se basa en los tokens acumulados desde la última inyección (valor interno, no configurable).
    /// </summary>
    public class ReinjectionPolicy
    {
        private readonly int _thresholdTokens;
        private int _accumulated;

        public ReinjectionPolicy(int thresholdTokens)
        {
            _thresholdTokens = thresholdTokens;
        }

        /// <summary>Suma los tokens del turno; devuelve true (y resetea) si toca reinyectar.</summary>
        public bool RegisterTurnAndShouldReinject(int turnTokens)
        {
            _accumulated += turnTokens;
            if (_accumulated >= _thresholdTokens)
            {
                _accumulated = 0;
                return true;
            }
            return false;
        }
    }
}
