using System;

namespace GxBrain.Core.Validation
{
    /// <summary>
    /// Decide si una validación de plan puede usar el corrector interno (Sentinel, que llama a un LLM por
    /// opencode) o no. Principio: cada componente corrige con el MISMO agente que conduce el turno.
    /// - Chat de GeneXus: sí (ahí el usuario configura literalmente los modelos).
    /// - Agente autónomo de KB: sí (con el modelo del propio agente).
    /// - Cliente MCP externo (Claude Code, opencode u otro por terminal): NO. El plugin no puede invocar
    ///   al agente que conduce; devuelve los errores del DryRun para que ESE agente corrija el plan.
    /// En GeneXus 16 no hay chat interno, así que el único conductor posible es el cliente externo → nunca
    /// corrige internamente (y además el build GX16 no arma el motor opencode del Sentinel).
    /// </summary>
    public static class CorrectionPolicy
    {
        /// <summary>Origen "chat": header X-GxBrain-Origin que pone el opencode.json interno del chat.</summary>
        public const string ChatOrigin = "chat";

        /// <summary>
        /// true = puede correr el corrector interno (Sentinel). false = cliente externo: se devuelven los
        /// errores del DryRun para que corrija el agente que conduce. Cualquier origen que no sea "chat"
        /// (terminal, ausente, "opencode" u otro) es externo.
        /// </summary>
        public static bool AllowsInternalCorrection(string callerOrigin, bool forAgent)
            => AllowsInternalLlm(callerOrigin, forAgent);

        /// <summary>
        /// true = el pedido puede usar un LLM interno de GxBrain (opencode): solo el chat de GeneXus y los
        /// agentes autónomos. Un cliente externo razona con su propio modelo; GxBrain no llama a otro por detrás.
        /// </summary>
        public static bool AllowsInternalLlm(string callerOrigin, bool forAgent)
        {
            if (forAgent) return true;
            return string.Equals(callerOrigin, ChatOrigin, StringComparison.OrdinalIgnoreCase);
        }
    }
}
