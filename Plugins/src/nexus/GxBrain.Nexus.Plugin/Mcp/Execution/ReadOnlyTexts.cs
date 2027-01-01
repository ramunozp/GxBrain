using System;
using System.Collections.Generic;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    /// <summary>Textos del modo solo lectura que cubre el flujo de fases y las tools sueltas (es, en, pt).</summary>
    public static class ReadOnlyTexts
    {
        /// <summary>Tool suelta de escritura con solo lectura: se rechaza en el momento, sin acumularla.</summary>
        public static string LooseToolRejected(string lang, string tool)
        {
            switch (Norm(lang))
            {
                case "en": return "Read-only mode is active: '" + tool + "' was not applied or queued. Use validate_plan to get the guide for doing it by hand in GeneXus.";
                case "pt": return "O modo somente leitura está ativo: '" + tool + "' não foi aplicada nem enfileirada. Use validate_plan para receber o guia de execução manual no GeneXus.";
                default:   return "El modo solo lectura está activo: '" + tool + "' no se aplicó ni quedó en cola. Usa validate_plan para recibir la guía de hacerlo a mano en GeneXus.";
            }
        }

        /// <summary>Abortar fases con solo lectura: no se deshace nada; se dice qué queda aplicado.</summary>
        public static string AbortBlocked(string lang, IReadOnlyList<string> applied)
        {
            var list = applied == null || applied.Count == 0 ? "-" : string.Join("; ", applied);
            switch (Norm(lang))
            {
                case "en": return "Read-only mode is active: nothing was undone. Still applied in the KB: " + list + ". The undo state is kept; disable read-only and abort again to undo it.";
                case "pt": return "O modo somente leitura está ativo: nada foi desfeito. Continua aplicado na KB: " + list + ". O estado para desfazer é mantido; desative o somente leitura e cancele de novo para desfazer.";
                default:   return "El modo solo lectura está activo: no se deshizo nada. Sigue aplicado en la KB: " + list + ". Se conserva el estado para deshacer; desactiva solo lectura y vuelve a abortar para deshacerlo.";
            }
        }

        /// <summary>Plan cancelado con solo lectura sin nada que deshacer: lo hecho a mano queda en la KB del usuario.</summary>
        public static string PhasesCancelledByHand(string lang)
        {
            switch (Norm(lang))
            {
                case "en": return "Phase plan cancelled. What you did by hand stays in your KB.";
                case "pt": return "Plano de fases cancelado. O que você fez à mão continua na sua KB.";
                default:   return "Plan de fases cancelado. Lo que hiciste a mano queda en tu KB.";
            }
        }

        /// <summary>Aviso una vez, al activar solo lectura con un plan de fases en curso.</summary>
        public static string PhaseNotice(string lang)
        {
            switch (Norm(lang))
            {
                case "en": return "Notice: read-only mode was enabled while a phase plan is in progress. Phases already applied stay in the KB; the rest must be done by hand.";
                case "pt": return "Aviso: o modo somente leitura foi ativado com um plano de fases em andamento. As fases já aplicadas continuam na KB; o restante deve ser feito manualmente.";
                default:   return "Aviso: se activó el modo solo lectura con un plan de fases en curso. Las fases ya aplicadas siguen en la KB; lo que falta debe hacerse a mano.";
            }
        }

        /// <summary>Respuesta de config al pedir activar solo lectura con una operación en curso.</summary>
        public static string ActivationDeferred(string lang)
        {
            switch (Norm(lang))
            {
                case "en": return "Read-only mode will take effect when the operation in progress ends (including its undo and temporary cleanup).";
                case "pt": return "O modo somente leitura entrará em vigor quando a operação em andamento terminar (incluindo o desfazer e a limpeza temporária).";
                default:   return "El modo solo lectura entrará en vigor cuando termine la operación en curso (incluidos su deshacer y la limpieza de temporales).";
            }
        }

        private static string Norm(string lang)
            => string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ? "en"
             : string.Equals(lang, "pt", StringComparison.OrdinalIgnoreCase) ? "pt" : "es";
    }
}
