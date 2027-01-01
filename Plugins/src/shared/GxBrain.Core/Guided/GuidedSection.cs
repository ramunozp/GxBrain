using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Core.Guided
{
    /// <summary>Acciones de un mismo objeto del plan, con su lugar en el orden de la guía.</summary>
    public sealed class GuidedSection
    {
        /// <summary>Orden de la categoría (menor = primero): módulo, dominios, otros, transacciones, grupos, procedimientos, pantallas.</summary>
        public int Rank { get; set; }

        /// <summary>Tipo del objeto en el descriptor del SDK (Module, Domain, Transaction, Group...). Vacío si el plan no lo trae.</summary>
        public string Type { get; set; }

        /// <summary>Nombre del objeto; null en la sección de acciones sin objeto identificable.</summary>
        public string Name { get; set; }

        /// <summary>Acciones del objeto, en el orden del plan.</summary>
        public List<ToolCallEntry> Actions { get; } = new List<ToolCallEntry>();
    }
}
