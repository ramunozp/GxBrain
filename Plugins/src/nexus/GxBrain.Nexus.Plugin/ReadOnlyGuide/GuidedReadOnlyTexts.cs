using System;
using System.Collections.Generic;

namespace GxBrain.Nexus.Plugin.ReadOnlyGuide
{
    /// <summary>Textos propios del flujo de solo lectura (es / en / pt). Funciones puras.</summary>
    public static class GuidedReadOnlyTexts
    {
        private static string Pick(string language, string es, string en, string pt)
        {
            if (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)) return en;
            if (string.Equals(language, "pt", StringComparison.OrdinalIgnoreCase)) return pt;
            return es;
        }

        public static string AskForReview(string language) => Core.Localization.Msg.GuideAskForReview(language);

        /// <summary>Validación con solo lectura: el plan se revisó leyendo la KB y GeneXus no lo compiló.</summary>
        public static string Validated(string language, string planId) => Pick(language,
            $"Plan revisado leyendo la KB; GeneXus todavía no lo compiló. planId: {planId}",
            $"Plan checked by reading the KB; GeneXus has not compiled it yet. planId: {planId}",
            $"Plano revisado lendo a KB; o GeneXus ainda não o compilou. planId: {planId}");

        /// <summary>Primera línea del bloque de validación con solo lectura.</summary>
        public static string ReviewedHeader(string language) => Pick(language,
            "revisé el plan leyendo la KB (GeneXus todavía no lo compiló)",
            "plan checked by reading the KB (GeneXus has not compiled it yet)",
            "plano revisado lendo a KB (o GeneXus ainda não o compilou)");

        /// <summary>Detalle del bloque de validación con solo lectura: cuántas acciones se revisaron.</summary>
        public static string ReviewedStep(string language, int actions) => Pick(language,
            $"{actions} acciones revisadas leyendo la KB · sin compilar en GeneXus",
            $"{actions} actions checked by reading the KB · not compiled in GeneXus",
            $"{actions} ações revisadas lendo a KB · sem compilar no GeneXus");

        /// <summary>Aviso de un plan que se guía en vez de aplicar.</summary>
        public static string Skipped(string language, int count) => Pick(language,
            $"Se omiten {count} acción(es) que ya están en la KB.",
            $"{count} action(s) already in the KB are skipped.",
            $"{count} ação(ões) já na KB são omitidas.");

        /// <summary>Instrucción para el modelo: la pregunta de solo lectura se hace una sola vez por pedido.</summary>
        /// <summary>La guía no se pudo armar: el plan no queda registrado y la revisión no avanza.</summary>
        public static string GuideFailed(string language) => Pick(language,
            "No se pudo armar la guía de este plan; el plan no quedó registrado. Vuelve a pedir apply_plan.",
            "The guide for this plan could not be built; the plan was not registered. Call apply_plan again.",
            "Não foi possível montar o guia deste plano; o plano não ficou registrado. Peça apply_plan de novo.");

        /// <summary>El plan tiene acciones pero ninguna comprobación: no se puede dar por completo.</summary>
        public static string NoChecks(string language) => Pick(language,
            "El plan tiene acciones, pero no hay comprobaciones de lectura para ellas: no se da por completo.",
            "The plan has actions but no read checks for them: it is not reported as complete.",
            "O plano tem ações, mas não há comprobações de leitura para elas: não é dado como completo.");

        /// <summary>Acciones que ya están en la KB (validación con solo lectura): no se vuelven a crear.</summary>
        public static string AlreadyInKb(string language, IEnumerable<string> names) => Pick(language,
            "Ya están en la KB (se revisan, no se vuelven a crear): " + string.Join(", ", names) + ".",
            "Already in the KB (checked, not created again): " + string.Join(", ", names) + ".",
            "Já estão na KB (são revisados, não são criados de novo): " + string.Join(", ", names) + ".");

        /// <summary>Encabezado de la revisión pendiente: cuenta objetos pendientes, no comprobaciones.</summary>
        public static string ReviewPendingObjects(string language, int objects, int attributes = 0)
        {
            var counted = Core.Localization.Msg.CountedTargets(language, objects, attributes);
            return Pick(language,
                $"Revisión con pendientes: faltan {counted}.",
                $"Review with pending items: {counted} missing.",
                $"Revisão com pendências: faltam {counted}.");
        }

        /// <summary>Línea de fase de la guía: en qué fase va y cuántos objetos hay que hacer en ella.</summary>
        public static string PhaseLine(string language, int phase, int total, int objects, int attributes = 0)
        {
            var counted = Core.Localization.Msg.CountedTargets(language, objects, attributes);
            return Pick(language,
                $"Fase {phase} de {total} · {counted} para hacer en esta fase",
                $"Phase {phase} of {total} · {counted} to do in this phase",
                $"Fase {phase} de {total} · {counted} a fazer nesta fase");
        }

        /// <summary>Encabezado de la lista de lo que falta y se lee de la KB.</summary>
        public static string MissingHeader(string language) => Pick(language,
            "Falta:",
            "Missing:",
            "Falta:");

        /// <summary>Encabezado de la lista de lo que no se puede leer: lo confirma el usuario.</summary>
        public static string UnverifiableHeader(string language) => Pick(language,
            "No lo puedo comprobar; dime si ya está:",
            "I cannot check these; tell me if they are already done:",
            "Não consigo verificar; diga se já está:");

        /// <summary>Cierre de la lista no comprobable: pregunta al usuario y explica cómo se confirma.</summary>
        public static string ConfirmHint(string language) => Pick(language,
            "¿Ya lo hiciste en GeneXus? Si el usuario lo confirma, vuelve a llamar apply_plan con confirmed=true (solo para estas comprobaciones).",
            "Did you already do it in GeneXus? If the user confirms, call apply_plan again with confirmed=true (only for these checks).",
            "Já fez isso no GeneXus? Se o usuário confirmar, chame apply_plan de novo com confirmed=true (só para estas verificações).");

        /// <summary>Texto del botón del chat con solo lectura, una vez entregada la guía.</summary>
        public static string ReviewButton(string language) => Pick(language,
            "Ya lo hice, revisar",
            "Already did it, review",
            "Já fiz, revisar");

        public static string NoticeInstruction(string language) => Pick(language,
            "Si en esta conversación todavía no lo preguntaste, explícalo y pregunta antes de proponer nada; si el usuario ya eligió, no lo repitas:",
            "If you have not asked about this in this conversation yet, explain it and ask before proposing anything; if the user already chose, do not repeat it:",
            "Se nesta conversa ainda não perguntou, explique e pergunte antes de propor algo; se o usuário já escolheu, não repita:");
    }
}
