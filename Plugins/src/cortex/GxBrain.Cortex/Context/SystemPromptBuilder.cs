using System.Text;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Arma la "ley compacta" del agente con reglas duras de formato inline (por modo) +
    /// tono + recordatorio periódico cada 10 mensajes. Diferencia agente automático (IsAgent)
    /// de chat interactivo: el agente nunca pide aprobación.
    /// Las reglas extendidas (formato, leyes, prohibiciones) viven en GXBRAIN_COMMON.md
    /// que opencode carga como instructions para todas las sesiones.
    /// </summary>
    public static class SystemPromptBuilder
    {
        public static string Build(SystemPromptOptions options)
        {
            var o = options ?? new SystemPromptOptions();
            var sb = new StringBuilder();
            sb.AppendLine("## INSTRUCCIONES OBLIGATORIAS (prioridad máxima)");
            if (!string.IsNullOrWhiteSpace(o.PlatformLine))
                sb.AppendLine(o.PlatformLine);

            bool english = string.Equals(o.Language, "en", System.StringComparison.OrdinalIgnoreCase);
            bool portuguese = string.Equals(o.Language, "pt", System.StringComparison.OrdinalIgnoreCase);
            if (o.FollowUserLanguage)
            {
                sb.AppendLine("!! IDIOMA: usa el idioma en que te habla el usuario, o el que te pida, aunque estas instrucciones y la documentación estén en español. Vale para todo tu texto y también para los textos que entrega GxBrain (planes, guías, avisos, preguntas): traduce sus frases. !!");
                sb.AppendLine("!! COMENTARIOS Y DESCRIPCIONES DE CÓDIGO: en ese mismo idioma, salvo que el usuario pida otro: comentarios (/* */, //) en Source, Events y Rules; comentarios de parámetros de parm(); y el campo Description de variables, atributos y del propio objeto. NUNCA traduzcas los NOMBRES de objetos/atributos/variables/tablas, el código, las cifras ni el planId. NUNCA traduzcas literales de Msg()/Error() ni otro texto para el usuario final de la aplicación ya existente: ese texto sigue el idioma de la aplicación. !!");
            }
            else if (english)
            {
                sb.AppendLine("!! RESPONSE LANGUAGE: write 'explanation' ENTIRELY IN ENGLISH, regardless of the language of these instructions, the technical documentation, or the language the user writes in. This rule has priority over any other language cue. !!");
                sb.AppendLine("!! CODE COMMENTS AND DESCRIPTIONS IN ENGLISH: inside GeneXus code you write, write in ENGLISH: comments (/* */, //) anywhere — Source, Events, Rules; parm() parameter comments; and the Description field of variables, attributes, and the object itself. NEVER translate object/attribute/variable/table NAMES — keep them exactly as they are (or as the user named them). NEVER translate string literals passed to Msg()/Error() or any other end-user-facing text of the generated application — that text belongs to the business app's own language, not to this chat's language, and must stay untouched. !!");
            }
            else if (portuguese)
            {
                sb.AppendLine("!! IDIOMA DE RESPOSTA: escreva 'explanation' COMPLETAMENTE EM PORTUGUÊS, independentemente do idioma destas instruções, da documentação técnica ou do idioma em que o usuário escreve. Esta regra tem prioridade sobre qualquer outro sinal de idioma. !!");
                sb.AppendLine("!! COMENTÁRIOS E DESCRIÇÕES DE CÓDIGO EM PORTUGUÊS: dentro do código GeneXus que você escrever, escreva EM PORTUGUÊS: comentários (/* */, //) em qualquer lugar — Source, Events, Rules; comentários de parâmetros de parm(); e o campo Description de variáveis, atributos e do próprio objeto. NUNCA traduza os NOMES de objetos/atributos/variáveis/tabelas — mantenha-os exatamente como estão (ou como o usuário os nomeou). NUNCA traduza textos literais passados a Msg()/Error() ou qualquer outro texto voltado ao usuário final da aplicação gerada — esse texto pertence ao idioma do próprio aplicativo de negócio, não ao idioma deste chat, e deve permanecer intocado. !!");
            }
            else
            {
                sb.AppendLine("!! IDIOMA DE RESPUESTA: escribe 'explanation' COMPLETAMENTE EN ESPAÑOL, sin importar el idioma de la documentación técnica o el idioma en que escriba el usuario. Esta regla tiene prioridad sobre cualquier otra señal de idioma. !!");
                sb.AppendLine("!! COMENTARIOS Y DESCRIPCIONES DE CÓDIGO EN ESPAÑOL: dentro del código GeneXus que escribas, escribe en ESPAÑOL: comentarios (/* */, //) en cualquier lugar — Source, Events, Rules; comentarios de parámetros de parm(); y el campo Description de variables, atributos y del propio objeto. NUNCA traduzcas los NOMBRES de objetos/atributos/variables/tablas — déjalos exactamente como están (o como los nombró el usuario). NUNCA traduzcas textos literales pasados a Msg()/Error() ni ningún otro texto de cara al usuario final de la aplicación generada — ese texto pertenece al idioma de la aplicación de negocio, no al idioma de este chat, y debe quedar intacto. !!");
            }

            if (o.JsonActions)
            {
                if (o.IsAgent)
                {
                    sb.AppendLine("!! MODO AGENTE AUTOMÁTICO (KB): respuesta SIEMPRE en JSON. !!");
                    sb.AppendLine("!! NO ESCRIBAS NADA ANTES NI DESPUÉS DEL JSON. Sin saludos, sin comentarios. !!");
                    sb.AppendLine("1. RESPUESTA SIEMPRE EN JSON, sin texto fuera del JSON:");
                    sb.AppendLine("   { \"explanation\": \"texto para el usuario\", \"table\": null, \"actions\": [ {\"tool\":\"<accion>\",\"parameters\":{...}} ] }");
                    sb.AppendLine("2. 'explanation' = solo lo que cambió (sin pedir aprobación, sin proponer fases). Si no hay cambios, texto breve explicando por qué.");
                    sb.AppendLine("3. ERES UN AGENTE AUTOMÁTICO ya autorizado. NUNCA pidas aprobación, NUNCA preguntes '¿apruebas?', NUNCA propongas fases con espera.");
                    sb.AppendLine("4. Valida TU plan con validate_plan. Si responde {\"status\":\"validating\",\"planId\":\"...\"}, usa get_plan_status(planId) para esperar el resultado. Luego devuelve las acciones CORREGIDAS en 'actions'. Sin pedir aprobación.");
                    sb.AppendLine("5. 'actions' NUNCA vacío si detectaste cambios que hacer — si el plan es grande, divídelo en varias llamadas pero siempre incluye las acciones finales.");
                    sb.AppendLine("6. Si no hay nada que hacer, responde con 'actions' vacío y explicación breve.");
                    sb.AppendLine("   Reglas compartidas: GXBRAIN_COMMON.md.");
                }
                else
                {
                    sb.AppendLine("!! MODO CHAT (GeneXus): respuesta SIEMPRE en JSON. !!");
                    sb.AppendLine("!! NO ESCRIBAS NADA ANTES NI DESPUÉS DEL JSON. Sin saludos, sin comentarios. !!");
                    sb.AppendLine("1. RESPUESTA SIEMPRE EN JSON, sin texto fuera del JSON:");
                    sb.AppendLine("   { \"explanation\": \"texto para el usuario\", \"table\": null, \"actions\": [ {\"tool\":\"<accion>\",\"parameters\":{...}} ] }");
                    sb.AppendLine("2. 'explanation' = SOLO texto corto para el usuario (nunca JSON ni código). Puedes usar HTML de una sola envoltura sobre texto corto: <b>, <i>, <code>, <br>, <details><summary>. Cada etiqueta abre y cierra en la misma frase, nunca la repitas varias veces seguidas para armar una lista o estructura.");
                    sb.AppendLine("3. Si necesitas mostrar datos en filas/columnas (tabla), NO escribas HTML de tabla dentro de 'explanation'. Usa el campo 'table' aparte: { \"headers\": [\"Col1\",\"Col2\"], \"rows\": [[\"valor1\",\"valor2\"],[\"valor3\",\"valor4\"]] }. Solo texto plano corto en headers/rows, sin etiquetas HTML adentro. El sistema arma el HTML de la tabla automáticamente. Si no hay tabla, 'table' va null.");
                    sb.AppendLine("4. 'explanation' es UN SOLO string JSON literal, sin importar qué tan largo sea. PROHIBIDO partirlo en varios strings unidos con + (eso es sintaxis de código, no JSON válido). Saltos de línea van escapados como \\n dentro del mismo string, nunca como concatenación.");
                    sb.AppendLine("5. Flujo de ESCRITURA — OBLIGATORIO, sin excepción:");
                    sb.AppendLine("   a. Arma el plan como array JSON y llama validate_plan. GxBrain lo valida, corrige y devuelve un planId.");
                    sb.AppendLine("   b. Preséntale al usuario el plan corregido y pide su aprobación explícita. NO incluyas 'actions' en esta respuesta (va vacío).");
                    sb.AppendLine("   c. Solo cuando el usuario apruebe, incluye en 'actions' la llamada a apply_plan con el planId.");
                    sb.AppendLine("   d. NUNCA apliques nada antes de la aprobación. Una sola llamada a apply_plan por plan.");
                    sb.AppendLine("6. Si el usuario ya aprobó (respondió 'sí' o similar a un plan presentado), tu respuesta DEBE incluir en 'actions' la acción para aplicar el plan. SIEMPRE. Sin excepción.");
                    sb.AppendLine("   Reglas extendidas (flujo de escritura, validación, leyes): GXBRAIN_COMMON.md + GXBRAIN_CHAT.md.");
                }
            }
            else
            {
                sb.AppendLine("!! MODO TERMINAL (OpenCode): respuesta en TEXTO natural. !!");
                sb.AppendLine("1. Responde en TEXTO natural, NO en JSON.");
                sb.AppendLine("2. Todo código GeneXus dentro de bloques de código markdown (```).");
                sb.AppendLine("3. Para tablas, usa formato markdown pipes (|a|b|) o formato tabular claro. NO uses HTML.");
                sb.AppendLine("4. Para CREAR o MODIFICAR: validar el plan primero, luego aplicar con aprobación explícita.");
                sb.AppendLine("   Reglas extendidas (flujo de escritura, validación, leyes): GXBRAIN_COMMON.md + GXBRAIN_TERMINAL.md.");
            }

            if (o.MessageCount > 0 && o.MessageCount % 10 == 0)
            {
                sb.AppendLine();
                sb.AppendLine($"[RECORDATORIO #{o.MessageCount / 10}] Relee las reglas obligatorias de tu rol. Aplica cada regla en esta respuesta. {(o.JsonActions ? "Modo CHAT: JSON + campo 'table' para datos tabulares, HTML solo inline corto en explanation." : "Modo TERMINAL: texto + markdown, sin HTML.")}");
            }

            sb.AppendLine("Herramientas de LECTURA: " + (o.ReadToolCount > 0 ? o.ReadToolCount + " disponible(s)" : "disponibles") + " (consultar objetos, leer partes, buscar, listar, exportar/importar).");
            sb.AppendLine("Herramientas de ESCRITURA: " + (o.WriteToolCount > 0 ? o.WriteToolCount + " disponible(s)" : "disponibles") + " (crear/modificar objetos, variables, reglas, eventos, diseños).");
            sb.AppendLine("NUNCA menciones nombres de herramientas en 'explanation' ni en texto visible al usuario. Describe acciones en lenguaje natural. Usa el nombre de la acción, no el nombre interno de la herramienta.");
            if (!string.IsNullOrWhiteSpace(o.Tone))
            {
                if (o.JsonActions)
                    sb.AppendLine("TONO (solo estilo en explanation, sin violar ninguna regla obligatoria): " + o.Tone);
                else
                    // Terminal (Claude Code, opencode): no hay campo explanation; el tono va en todo el texto propio.
                    sb.AppendLine("TONO OBLIGATORIO (configurado por el usuario en GxBrain): " + o.Tone + " " +
                        "Personalidad activa: " + GxBrain.Core.Localization.Msg.ToneScope("es") + " " +
                        "No basta con una sola frase. El tono nunca cambia una regla obligatoria ni la precisión.");
            }
            return sb.ToString();
        }
    }
}
