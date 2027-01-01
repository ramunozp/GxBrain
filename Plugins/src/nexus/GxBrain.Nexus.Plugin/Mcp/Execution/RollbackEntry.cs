using System.Collections.Generic;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>Operación inversa a aplicar para deshacer una action ya ejecutada.</summary>
    public class RollbackEntry
    {
        public string Tool { get; set; }
        public Dictionary<string, object> Parameters { get; set; }
        public string Description { get; set; }

        /// <summary>
        /// true = se ejecuta al final del rollback, después de todas las entradas normales. Lo usan los
        /// borrados de atributos que el plan creó: GeneXus no borra un atributo mientras una Transaction lo
        /// use, así que primero se deshacen los objetos y recién después se borran sus atributos.
        /// </summary>
        public bool Deferred { get; set; }

        /// <summary>
        /// true = deshacer de la acción que falló (pudo no haber escrito nada): se intenta igual, pero si no
        /// se puede no se informa como pendiente.
        /// </summary>
        public bool BestEffort { get; set; }

        /// <summary>
        /// true = marca de una acción aplicada que no tiene inversa: no ejecuta nada y el rollback la informa
        /// como no reversible.
        /// </summary>
        public bool Irreversible { get; set; }

        /// <summary>
        /// Corrida (RunId del plan de fases) a la que pertenece. null = sin asignar (RollbackManager le pone la
        /// corrida activa al apilarla); <see cref="RollbackManager.OutsidePlan"/> = escritura ajena al plan.
        /// </summary>
        public string Owner { get; set; }
    }
}
