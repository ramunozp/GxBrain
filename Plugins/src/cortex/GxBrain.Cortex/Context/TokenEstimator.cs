namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Estimación grosera de tokens para presupuesto/observabilidad (no exacta): ~4 chars por token.
    /// Lógica pura.
    /// </summary>
    public static class TokenEstimator
    {
        public static int Estimate(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            return (text.Length + 3) / 4;
        }
    }
}
