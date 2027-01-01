namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>Texto del campo "instructions" de initialize para clientes MCP externos.</summary>
    public static class McpServerInstructions
    {
        // El formato GxBrain va primero: Claude Code corta las instrucciones de un servidor MCP a los 4.096
        // caracteres (ver test Instrucciones_CabenEnElLimiteDeClaudeCode), y esto es lo que más se ve.
        public static string Get() => GxBrain.Core.Formatting.GxBrainBlocks.FormatGuide() + "\n\n" + Base()
#if GX16
            + "\n\n" + GxBrain.Cortex.Context.GxVersionKnowledge.Gx16Notice
#endif
            ;

        private static string Base() => string.Join("\n",
            "GxBrain expone la KB de GeneXus abierta.",
            "",
            "Sesión: GxBrain exige una sesión de GitHub. Si no la hay, llama gxbrain_login, muestra al usuario el código y la URL, " +
            "y espera con gxbrain_login_status hasta que devuelva logged_in.",
            "",
            "Camino obligatorio para cualquier cambio:",
            "1. get_context con el pedido del usuario ANTES de escribir código GeneXus: trae leyes, skills por tipo de objeto, RAG y el objeto real. No escribas de memoria.",
            "2. Lee el objeto real con las tools de lectura.",
            "3. validate_plan con todas las acciones (valida contra GeneXus). Si el plan no pasa, corrige con los errores reales que devuelve y vuelve a validar. Si devuelve fases, síguelas con confirm_phases.",
            "4. Muestra el plan al usuario y pide su aprobación explícita.",
            "5. apply_plan con el planId devuelto por validate_plan.",
            "No llames validate_plan de la fase siguiente hasta recibir la respuesta de apply_plan de la actual.",
            "Las tools de escritura sueltas se rechazan para clientes externos, igual que apply_plan con 'actions' inline: usa validate_plan y apply_plan. " +
            "Sin un get_context en los últimos 30 minutos no se acepta ninguna escritura.",
            "",
            "Reglas clave:",
            "- Crea cada objeto completo en su primer plan (clave con autonumber=true si corresponde, todos sus atributos, reglas y eventos); " +
            "los grupos de subtipos, en el mismo plan y antes de la Transaction que los usa. No planifiques 'modificar después' lo que estás creando.",
            "- Antes de proponer transacciones: si una FK también llega vía otra FK (aunque esa sea un subtipo), quedará inferida " +
            "y no se guarda; dale un subtipo propio o quítala. Ver genexus-modelado-datos.",
            "- Confirma que el objeto existe (check_object_exists) y lee su estado antes de modificarlo. Si el usuario dice que ya lo corrigió o una escritura falló, vuelve a leerlo.",
            "- No inventes objetos, atributos, tipos, parts, tools ni parámetros. Si una tool devuelve error, repórtalo tal cual.",
            "- EventsPart usa el formato Event 'Nombre' ... EndEvent.",
            "- set_part_content reemplaza todo el contenido; para agregar usa add_rule o add_event.",
            "- En las acciones: primero create_object, luego variables/atributos/items y al final el código.",
            "- Crea cada objeto directamente en su módulo con el parámetro module; move_object_to_folder solo para objetos que ya existían.",
            "- Si el objeto puede venir de un patrón (WorkWithPlus), verifícalo con get_instance_for_generated_object antes de modificarlo.",
            "- Configuración (carpeta web): .\\gxbrain.cmd config get, muestra valores, pregunta y cambia con config set <opción> <valor>.");
    }
}
