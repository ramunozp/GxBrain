using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    public interface IKbTool
    {
        /// <summary>Nombre único de la tool (snake_case, usado por MCP).</summary>
        string Name { get; }

        /// <summary>Descripción clara del propósito de la tool.</summary>
        string Description { get; }

        /// <summary>Parámetros que acepta la tool (JSON Schema).</summary>
        IReadOnlyList<ToolParameter> Parameters { get; }

        /// <summary>
        /// Tipos de objeto GeneXus a los que aplica esta tool.
        /// Null significa que aplica a todos los tipos.
        /// </summary>
        IReadOnlyList<string> ApplicableTypes { get; }

        /// <summary>
        /// Part del SDK que debe existir en el objeto para que esta tool sea válida.
        /// Null si no requiere un Part específico.
        /// </summary>
        string RequiredPart { get; }

        /// <summary>
        /// Indica si la tool solo lee datos sin modificar la KB.
        /// True = puede ejecutarse directamente sin diff.
        /// </summary>
        bool IsReadOnly { get; }

        /// <summary>
        /// Indica si la tool requiere diff approval antes de marcar dirty.
        /// True = necesita aprobación del usuario en diff panel antes de invalidar cache.
        /// False = se ejecuta directamente, marcar dirty inmediatamente después de éxito.
        /// Default = true (la mayoría de tools mutantes requieren approval).
        /// </summary>
        bool RequiresDiffApproval { get; }

        /// <summary>Ejecuta la tool con los parámetros dados.</summary>
        ToolResult Execute(SessionContext session, IReadOnlyDictionary<string, object> parameters);

        /// <summary>
        /// Describe una acción concreta de esta tool con los parámetros dados,
        /// en texto legible para el usuario (nunca expone el nombre interno de la tool).
        /// </summary>
        string DescribeAction(IReadOnlyDictionary<string, object> parameters);
    }
}
