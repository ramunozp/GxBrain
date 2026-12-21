namespace GxBrain.Core.Models
{
    /// <summary>
    /// Intención clasificada de un pedido de chat (vía LLM barato, ver
    /// GxBrainCoordinator.ClassifyRequestIntent) — usada por ContextService.BuildPromptContext para
    /// podar selectivamente MentionedRag/relaciones cuando no aportan valor al pedido concreto.
    /// Verificado en log real (2026-07-20, KB U14_SantaRita_NetCore/DATA100): un pedido de "agrega
    /// comentarios al codigo de ProcessOP" (109 líneas) generó 86.7KB de dynamicContext por incluir
    /// relaciones y RAG por mención que el pedido no necesitaba — de ahí esta clasificación.
    /// </summary>
    public enum RequestCategory
    {
        /// <summary>Comentar/documentar código existente. Poda MentionedRag y relaciones.</summary>
        Comment,

        /// <summary>Consulta/explicación de solo lectura. Poda MentionedRag y relaciones.</summary>
        Query,

        /// <summary>Diagnóstico de un error puntual. Poda MentionedRag y relaciones.</summary>
        ErrorDiagnosis,

        /// <summary>Modificar lógica de un objeto existente. Poda SOLO MentionedRag (conservador:
        /// las relaciones pueden importar si el cambio afecta una interfaz/atributo compartido).</summary>
        Modify,

        /// <summary>Crear un objeto nuevo. Sin poda: no tiene relaciones/contenido previo y el RAG
        /// amplio puede explicar cómo construir bien ese tipo de objeto.</summary>
        Create,

        /// <summary>Eliminar lógica u objeto. Sin poda: las relaciones son MÁS importantes aquí
        /// (detectar impacto en quién depende de lo que se borra), no menos.</summary>
        Delete,

        /// <summary>Refactor que toca varios objetos relacionados. Sin poda: por definición necesita
        /// las relaciones para entender cómo interactúan.</summary>
        RefactorMultiObject
    }
}
