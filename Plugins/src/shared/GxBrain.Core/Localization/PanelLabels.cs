using System;
using System.Collections.Generic;

namespace GxBrain.Core.Localization
{
    /// <summary>
    /// Textos fijos de la interfaz del panel (chrome: botones, modal de configuración, disclaimer,
    /// badges, etiquetas de acción/part) que NO dependen del tono elegido — a diferencia de
    /// ToneLibrary.UIes/UIen/UIpt (send/placeholder/etc., que sí varían por personaje).
    /// Se sirven como un diccionario plano (JSON) al panel vía BuildSettingsJson(), bajo la clave
    /// "labels", y el JS los aplica una vez al cargar y cada vez que cambia el idioma.
    /// </summary>
    public static class PanelLabels
    {
        public static Dictionary<string, string> Build(string language)
        {
            bool en = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
            bool pt = string.Equals(language, "pt", StringComparison.OrdinalIgnoreCase);
            string Pick(string es, string enV, string ptV) => en ? enV : (pt ? ptV : es);

            return new Dictionary<string, string>
            {
                ["sessionBtn"] = Pick("+", "+", "+"), // solo ícono: el tooltip dice "Nueva sesión"
                ["newSession"] = Pick("Nueva sesión", "New session", "Nova sessão"),
                ["newSessionAsk"] = Pick("¿Empezar una nueva sesión?", "Start a new session?", "Iniciar uma nova sessão?"),
                ["newSessionDesc"] = Pick(
                    "Se limpia el chat y se descarta el plan pendiente. Si hay fases en curso, se revierten.",
                    "The chat is cleared and the pending plan is discarded. Phases in progress are rolled back.",
                    "O chat é limpo e o plano pendente é descartado. Fases em andamento são revertidas."),
                ["settings"] = Pick("Configuración", "Settings", "Configurações"),
                ["chatModel"] = Pick("Modelo del chat", "Chat model", "Modelo do chat"),
                ["reasoningLevel"] = Pick("Nivel de razonamiento", "Reasoning level", "Nível de raciocínio"),
                ["messageBox"] = Pick("Mensaje para GxBrain", "Message to GxBrain", "Mensagem para o GxBrain"),
                ["loadingModels"] = Pick("Cargando modelos...", "Loading models...", "Carregando modelos..."),
                ["configTitle"] = Pick("⚙ Configuración", "⚙ Settings", "⚙ Configurações"),
                ["save"] = Pick("Guardar", "Save", "Salvar"),
                ["agentModel"] = Pick("Modelo del Agente (debe ser un modelo rápido)", "Agent Model (must be a fast model)", "Modelo do Agente (deve ser um modelo rápido)"),
                ["loading"] = Pick("Cargando...", "Loading...", "Carregando..."),
                ["agentDesc"] = Pick("Ejecuta acciones sobre la KB", "Executes actions on the KB", "Executa ações na KB"),
                ["responseTone"] = Pick("Tono de Respuesta", "Response Tone", "Tom de Resposta"),
                ["language"] = Pick("Idioma:", "Language:", "Idioma:"),
                ["readOnly"] = Pick("Solo Lectura", "Read Only", "Somente Leitura"),
                ["readOnlyDesc"] = Pick("Desactivar permite escritura en KB", "Disabling allows writing to the KB", "Desativar permite escrita na KB"),
                ["maxResponseTime"] = Pick("Tiempo máx. respuesta (seg)", "Max. response time (sec)", "Tempo máx. de resposta (seg)"),
                ["excludeFromFunctional"] = Pick("Excluir del reporte funcional", "Exclude from functional report", "Excluir do relatório funcional"),
                ["excludePlaceholder"] = Pick("NombreObjeto1, NombreObjeto2...", "ObjectName1, ObjectName2...", "NomeObjeto1, NomeObjeto2..."),
                ["excludeDesc"] = Pick(
                    "Nombres de objetos separados por coma — GAM, módulo Control y Logs_Save/Logs_Session ya se excluyen siempre",
                    "Object names separated by comma — GAM, the Control module, and Logs_Save/Logs_Session are always excluded",
                    "Nomes de objetos separados por vírgula — GAM, módulo Control e Logs_Save/Logs_Session já são sempre excluídos"),
                ["close"] = Pick("Cerrar", "Close", "Fechar"),
                ["discTitle"] = Pick("⚠ Advertencia — Solo Lectura", "⚠ Warning — Read Only", "⚠ Aviso — Somente Leitura"),
                ["discP1"] = Pick(
                    "Al desactivar el modo solo lectura, GxBrain podrá escribir directamente en la KB. Los cambios no se pueden deshacer automáticamente.",
                    "By disabling read-only mode, GxBrain will be able to write directly to the KB. Changes cannot be undone automatically.",
                    "Ao desativar o modo somente leitura, o GxBrain poderá escrever diretamente na KB. As mudanças não podem ser desfeitas automaticamente."),
                ["discP2"] = Pick(
                    "El autor del plugin no se hace responsable por daños o pérdida de datos.",
                    "The plugin author is not responsible for damages or data loss.",
                    "O autor do plugin não se responsabiliza por danos ou perda de dados."),
                ["discP3"] = Pick("¿Confirmas que entiendes los riesgos?", "Do you confirm you understand the risks?", "Você confirma que entende os riscos?"),
                ["discAccept"] = Pick("Acepto los riesgos", "I accept the risks", "Aceito os riscos"),
                ["cancel"] = Pick("Cancelar", "Cancel", "Cancelar"),
                ["preparingContext"] = Pick("Preparando el contexto de la KB…", "Preparing the KB context…", "Preparando o contexto da KB…"),
                ["generatingContext"] = Pick("Generando contexto…", "Generating context…", "Gerando contexto…"),
                ["startChat"] = Pick("Iniciar chat", "Start chat", "Iniciar chat"),
                ["stop"] = Pick("⏹ Detener", "⏹ Stop", "⏹ Parar"),
                ["stopping"] = Pick("⏹ Deteniendo…", "⏹ Stopping…", "⏹ Parando…"),
                ["stoppingWait"] = Pick(
                    "Deteniendo… esperando el punto seguro para cortar todo.",
                    "Stopping… waiting for the safe point to cut everything off.",
                    "Parando… aguardando o ponto seguro para cortar tudo."),
                ["copy"] = Pick("Copiar", "Copy", "Copiar"),
                ["copyOk"] = Pick("OK", "OK", "OK"),
                ["cached"] = Pick("CACHÉ", "CACHED", "CACHE"),
                ["applied"] = Pick("APLICADO", "APPLIED", "APLICADO"),
                ["notApplied"] = Pick("NO APLICADO", "NOT APPLIED", "NÃO APLICADO"),
                ["you"] = Pick("Tú", "You", "Você"),
                ["planPrefix"] = Pick("Plan: ", "Plan: ", "Plano: "),
                ["planSuffix"] = Pick(" acción(es) — ", " action(s) — ", " ação(ões) — "),
                ["action"] = Pick("Acción", "Action", "Ação"),
                ["confirmPlan"] = Pick("✓ Confirmar Plan", "✓ Confirm Plan", "✓ Confirmar Plano"),
                ["cancelX"] = Pick("✗ Cancelar", "✗ Cancel", "✗ Cancelar"),
                ["partSource"] = Pick("el código", "the code", "o código"),
                ["partRules"] = Pick("las reglas y parámetros", "the rules and parameters", "as regras e parâmetros"),
                ["partVariables"] = Pick("las variables", "the variables", "as variáveis"),
                ["partEvents"] = Pick("los eventos", "the events", "os eventos"),
                ["partWebForm"] = Pick("el formulario web", "the web form", "o formulário web"),
                ["partForm"] = Pick("el formulario", "the form", "o formulário"),
                ["partTable"] = Pick("la tabla", "the table", "a tabela"),
                ["phasePlanPrefix"] = Pick("Plan de fases (", "Phase plan (", "Plano de fases ("),
                ["phasePlanSuffix"] = Pick(") — ", ") — ", ") — "),
                ["phase"] = Pick("Fase", "Phase", "Fase"),
                ["approvePhasePlan"] = Pick("✓ Aprobar Plan de Fases", "✓ Approve Phase Plan", "✓ Aprovar Plano de Fases"),
                ["reportSections"] = Pick("Secciones del reporte", "Report sections", "Seções do relatório"),
                ["functional"] = Pick("Funcional", "Functional", "Funcional"),
                ["technical"] = Pick("Técnico", "Technical", "Técnico"),
                ["animateFlow"] = Pick(
                    "Animar el flujo en los diagramas de secuencia/dependencias",
                    "Animate flow in sequence/dependency diagrams",
                    "Animar o fluxo nos diagramas de sequência/dependências"),
                ["generateReport"] = Pick("📄 Generar reporte", "📄 Generate report", "📄 Gerar relatório"),
                ["reportStarted"] = Pick("✓ Generación iniciada", "✓ Generation started", "✓ Geração iniciada"),
                ["cancelledX"] = Pick("✗ Cancelado", "✗ Cancelled", "✗ Cancelado"),
                ["errorPrefix"] = Pick("Error: ", "Error: ", "Erro: "),
                ["generatingContextWait"] = Pick(
                    "Generando el contexto de la KB… espera unos segundos.",
                    "Generating the KB context… wait a few seconds.",
                    "Gerando o contexto da KB… aguarde alguns segundos."),
                ["planConfirmed"] = Pick("✓ Plan confirmado", "✓ Plan confirmed", "✓ Plano confirmado"),
                ["planCancelled"] = Pick("✗ Plan cancelado", "✗ Plan cancelled", "✗ Plano cancelado"),
                ["phasesStarted"] = Pick("✓ Fases iniciadas. Ejecutando fase 1…", "✓ Phases started. Running phase 1…", "✓ Fases iniciadas. Executando fase 1…"),
                ["noModels"] = Pick("Sin modelos", "No models", "Sem modelos"),
                ["selectModel"] = Pick("-- Seleccionar modelo --", "-- Select model --", "-- Selecionar modelo --"),
                ["apiKeyOf"] = Pick("API key de ", "API key for ", "API key de "),
                ["configuredFor"] = Pick("Configurada para ", "Configured for ", "Configurada para "),
                ["noKeyFor"] = Pick("Sin key para ", "No key for ", "Sem key para "),
            };
        }
    }
}
