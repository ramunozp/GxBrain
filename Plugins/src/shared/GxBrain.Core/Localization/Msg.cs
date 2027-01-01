using System;
using System.Linq;

namespace GxBrain.Core.Localization
{
    /// <summary>
    /// Mensajes de estado/error cortos que el propio plugin le muestra al usuario en el chat
    /// (no pasan por el LLM). Trilingüe: es (default, neutro) / en / pt. Ver también SystemPromptBuilder
    /// (idioma de la respuesta del LLM) y DocumentationPipeline (idioma del reporte).
    /// </summary>
    public static class Msg
    {
        private static bool IsEn(string language) => string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        private static bool IsPt(string language) => string.Equals(language, "pt", StringComparison.OrdinalIgnoreCase);

        private static string Pick(string language, string es, string en, string pt)
        {
            if (IsEn(language)) return en;
            if (IsPt(language)) return pt;
            return es;
        }

        // ── Tono (recordatorio para el modelo en las respuestas MCP) ─────────

        /// <summary>Alcance del tono: la misma regla en el recordatorio, el system prompt y las instrucciones.</summary>
        public static string ToneScope(string language) => Pick(language,
            "aplícalo desde la primera línea del turno, de forma clara y constante, en TODO el texto en lenguaje natural que escribas: " +
            "bloques \"pensando\", títulos y explicaciones de tus propios bloques, preguntas, avisos y cierres. Solo van literales los datos: " +
            "nombres de objetos y atributos, código, cifras, planId y lo que GxBrain entrega para copiar (bloques \"GXBRAIN EN ACCIÓN\" " +
            "y \"=== PARA EL USUARIO (mostrar tal cual) ===\").",
            "apply it from the first line of the turn, clearly and consistently, to ALL the natural-language text you write: " +
            "\"pensando\" blocks, titles and explanations of your own blocks, questions, warnings and closings. Only the data stays literal: " +
            "object and attribute names, code, figures, planId and what GxBrain hands you to copy (\"GXBRAIN EN ACCIÓN\" blocks " +
            "and \"=== PARA EL USUARIO (mostrar tal cual) ===\").",
            "aplique-o desde a primeira linha do turno, de forma clara e constante, em TODO o texto em linguagem natural que você escrever: " +
            "blocos \"pensando\", títulos e explicações dos seus próprios blocos, perguntas, avisos e encerramentos. Só ficam literais os dados: " +
            "nomes de objetos e atributos, código, números, planId e o que o GxBrain entrega para copiar (blocos \"GXBRAIN EN ACCIÓN\" " +
            "e \"=== PARA EL USUARIO (mostrar tal cual) ===\").");

        public static string ActiveToneReminder(string language, string toneName) => Pick(language,
            $"Tono activo: {toneName} — {ToneScope(language)}",
            $"Active tone: {toneName} — {ToneScope(language)}",
            $"Tom ativo: {toneName} — {ToneScope(language)}");

        // Para las instrucciones que acompañan un plan: la sección literal no apaga el tono en el resto.
        public const string ToneOutsideUserSection =
            "dentro de esa sección no cambies nada por el tono; todo lo demás que escribas (\"pensando\", títulos propios, " +
            "preguntas y cierres) sigue con el tono activo, si hay uno";

        // Cliente externo: la copia literal no obliga a mostrar el plan en un idioma que el usuario no usa.
        public const string UserSectionLanguage =
            "si el usuario te habla en otro idioma o pidió uno, traduce a ese idioma solo las frases de esa sección y deja " +
            "idénticos nombres, código, cifras, planId y el formato";

        // ── GxBrainCoordinator.Chat.cs ───────────────────────────────────────

        public static string ContextGeneratingRaw(string language) => Pick(language,
            "Generando el contexto de la KB… espera unos segundos.",
            "Generating the KB context… wait a few seconds.",
            "Gerando o contexto da KB… aguarde alguns segundos.");

        public static string ContextUpdatedWithChanges(string language, int added, int removed, int modified) => Pick(language,
            $"Contexto actualizado: +{added} nuevos, -{removed} eliminados, ~{modified} modificados.",
            $"Context updated: +{added} new, -{removed} removed, ~{modified} modified.",
            $"Contexto atualizado: +{added} novos, -{removed} removidos, ~{modified} modificados.");

        public static string ContextUpdatedNoChanges(string language) => Pick(language,
            "Contexto actualizado: sin cambios detectados en la KB.",
            "Context updated: no changes detected in the KB.",
            "Contexto atualizado: nenhuma mudança detectada na KB.");

        public static string ContextUpdateFailed(string language, string exMessage) => Pick(language,
            "No se pudo actualizar el contexto: " + exMessage,
            "Could not update the context: " + exMessage,
            "Não foi possível atualizar o contexto: " + exMessage);

        public static string DocsPickSections(string language, string docsView) => Pick(language,
            "📚 Elige qué secciones incluir en el reporte " + docsView + ":",
            "📚 Choose which sections to include in the " + docsView + " report:",
            "📚 Escolha quais seções incluir no relatório " + docsView + ":");

        public static string PendingPlanExists(string language, string summary) => Pick(language,
            $"Tienes un plan pendiente sin resolver ({summary}). Apruébalo o cancélalo con los botones de arriba antes de pedir algo nuevo.",
            $"You have an unresolved pending plan ({summary}). Approve or cancel it with the buttons above before asking for something new.",
            $"Você tem um plano pendente sem resolver ({summary}). Aprove ou cancele com os botões acima antes de pedir algo novo.");

        public static string PhasesSplit(string language, int phaseCount) => Pick(language,
            $"Tu pedido fue dividido en <b>{phaseCount} fases</b>. Revisa el plan y confirma para que GxBrain las ejecute en orden.",
            $"Your request was split into <b>{phaseCount} phases</b>. Review the plan and confirm so GxBrain runs them in order.",
            $"Seu pedido foi dividido em <b>{phaseCount} fases</b>. Revise o plano e confirme para que o GxBrain as execute em ordem.");

        public static string OperationCancelled(string language) => Pick(language,
            "⏹ Se detuvieron todas las tareas en curso.",
            "⏹ All ongoing tasks were stopped.",
            "⏹ Todas as tarefas em andamento foram interrompidas.");

        public static string AiEngineUnavailableRetry(string language) => Pick(language,
            "El motor de IA no está disponible. Espera unos segundos e inténtalo de nuevo; si continúa, revisa el modelo y su API key en los ajustes del chat.",
            "The AI engine is not available. Wait a few seconds and retry; if it persists, check the model and its API key in chat settings.",
            "O motor de IA não está disponível. Aguarde alguns segundos e tente novamente; se persistir, revise o modelo e sua API key nas configurações do chat.");

        // No response generada a un prompt largo (Chat.cs ~L412-414)
        public static string NoSubstantiveResponse(string language) => Pick(language,
            "El asistente no generó respuesta. Si el problema persiste, inicia una nueva conversación.",
            "The assistant did not generate a response. If the problem persists, start a new conversation.",
            "O assistente não gerou resposta. Se o problema persistir, inicie uma nova conversa.");

        // ── GxBrainCoordinator.EngineHelpers.cs ──────────────────────────────

        public static string NoModelConfigured(string language) => Pick(language,
            "No hay un modelo de IA configurado. Elige un modelo en los ajustes del chat antes de escribir.",
            "No AI model is configured. Choose a model in chat settings before writing.",
            "Nenhum modelo de IA está configurado. Escolha um modelo nas configurações do chat antes de escrever.");

        public static string AiEngineStartTimeout(string language) => Pick(language,
            "El motor de IA no pudo iniciarse en 2 minutos. Revisa el modelo y su API key.",
            "The AI engine could not start within 2 minutes. Check the model and its API key.",
            "O motor de IA não conseguiu iniciar em 2 minutos. Revise o modelo e sua API key.");

        public static string AiEngineUnavailableCheckSettings(string language) => Pick(language,
            "El motor de IA no está disponible. Revisa el modelo y su API key en los ajustes.",
            "The AI engine is not available. Check the model and its API key in settings.",
            "O motor de IA não está disponível. Revise o modelo e sua API key nas configurações.");

        public static string TimeoutFree(string language, string modelRef, string timeoutMsg) => Pick(language,
            modelRef + " no respondió dentro del tiempo configurado (" + timeoutMsg + "). Los modelos gratuitos pueden estar en cola de espera o tardar más en arrancar. Inténtalo de nuevo en unos segundos. Si sigue fallando, aumenta el tiempo máximo en Ajustes o cambia a otro modelo.",
            modelRef + " did not respond within the configured time (" + timeoutMsg + "). Free models can be queued or slower to start. Try again in a few seconds. If it keeps failing, increase the max time in Settings or switch models.",
            modelRef + " não respondeu dentro do tempo configurado (" + timeoutMsg + "). Modelos gratuitos podem estar na fila ou demorar mais para iniciar. Tente novamente em alguns segundos. Se continuar falhando, aumente o tempo máximo nas Configurações ou troque de modelo.");

        public static string TimeoutPaid(string language, string modelRef, string timeoutMsg) => Pick(language,
            modelRef + " no respondió dentro del tiempo configurado (" + timeoutMsg + "). Puedes probar de nuevo, reducir el tamaño del pedido, o aumentar el tiempo máximo en Ajustes.",
            modelRef + " did not respond within the configured time (" + timeoutMsg + "). You can try again, reduce the request size, or increase the max time in Settings.",
            modelRef + " não respondeu dentro do tempo configurado (" + timeoutMsg + "). Você pode tentar novamente, reduzir o tamanho do pedido, ou aumentar o tempo máximo nas Configurações.");

        public static string AuthFree(string language, string modelRef) => Pick(language,
            modelRef + " requiere autenticación aunque sea gratuito. Configura la API key del proveedor en Ajustes del chat.",
            modelRef + " requires authentication even though it's free. Configure the provider's API key in chat Settings.",
            modelRef + " requer autenticação mesmo sendo gratuito. Configure a API key do provedor nas Configurações do chat.");

        public static string AuthPaid(string language, string modelRef) => Pick(language,
            modelRef + " no pudo autenticarse: falta la API key o es inválida. Configúrala en Ajustes del chat.",
            modelRef + " could not authenticate: the API key is missing or invalid. Configure it in chat Settings.",
            modelRef + " não conseguiu se autenticar: falta a API key ou é inválida. Configure-a nas Configurações do chat.");

        public static string QuotaFree(string language, string modelRef) => Pick(language,
            modelRef + " alcanzó el límite de uso gratuito. Los modelos gratuitos tienen cuota diaria o mensual. Prueba más tarde, cambia a otro modelo gratuito, o usa un modelo de pago.",
            modelRef + " reached the free usage limit. Free models have a daily or monthly quota. Try later, switch to another free model, or use a paid model.",
            modelRef + " atingiu o limite de uso gratuito. Modelos gratuitos têm cota diária ou mensal. Tente mais tarde, troque para outro modelo gratuito, ou use um modelo pago.");

        public static string QuotaPaid(string language, string modelRef) => Pick(language,
            modelRef + " no tiene crédito o cuota disponible. Recarga saldo en tu cuenta del proveedor o cambia de modelo en Ajustes.",
            modelRef + " has no credit or quota available. Top up your balance with the provider or switch models in Settings.",
            modelRef + " não tem crédito ou cota disponível. Recarregue o saldo na sua conta do provedor ou troque de modelo nas Configurações.");

        public static string GenericErrorFree(string language, string modelRef, string detail) => Pick(language,
            modelRef + " devolvió un error. Los modelos gratuitos pueden fallar ocasionalmente. Prueba de nuevo o cambia de modelo en Ajustes. (Detalle: " + detail + ")",
            modelRef + " returned an error. Free models can occasionally fail. Try again or switch models in Settings. (Detail: " + detail + ")",
            modelRef + " retornou um erro. Modelos gratuitos podem falhar ocasionalmente. Tente novamente ou troque de modelo nas Configurações. (Detalhe: " + detail + ")");

        public static string GenericErrorPaid(string language, string modelRef, string detail) => Pick(language,
            modelRef + " devolvió un error. Prueba de nuevo o cambia de modelo en Ajustes. (Detalle: " + detail + ")",
            modelRef + " returned an error. Try again or switch models in Settings. (Detail: " + detail + ")",
            modelRef + " retornou um erro. Tente novamente ou troque de modelo nas Configurações. (Detalhe: " + detail + ")");

        // modelRef helper: "el modelo configurado" / "el modelo 'X'" con sus 3 variantes.
        public static string ModelRef(string language, string model)
        {
            if (string.IsNullOrWhiteSpace(model))
                return Pick(language, "el modelo configurado", "the configured model", "o modelo configurado");
            return Pick(language, "el modelo '" + model + "'", "model '" + model + "'", "o modelo '" + model + "'");
        }

        // ── GxBrainCoordinator.Docs.cs ────────────────────────────────────────

        public static string AiEngineNotReadyYet(string language) => Pick(language,
            "El motor de IA todavía no está listo — prueba de nuevo en unos segundos.",
            "The AI engine is not ready yet — try again in a few seconds.",
            "O motor de IA ainda não está pronto — tente novamente em alguns segundos.");

        public static string DocsAlreadyRunning(string language) => Pick(language,
            "Ya hay una generación de documentación en curso. El avance se muestra en el panel del IDE y los archivos aparecen en web/GxBrain/docs.",
            "A documentation generation is already running. Progress shows in the IDE panel and files appear in web/GxBrain/docs.",
            "Já há uma geração de documentação em andamento. O progresso aparece no painel do IDE e os arquivos ficam em web/GxBrain/docs.");

        public static string DocsFailed(string language, string exMessage) => Pick(language,
            "❌ La documentación falló: " + exMessage,
            "❌ Documentation failed: " + exMessage,
            "❌ A documentação falhou: " + exMessage);

        public static string DocsGenerating(string language, string view) => Pick(language,
            "📚 Generando la documentación (" + view + ") por secciones — pedidos cortos al modelo, sin riesgo de timeout. El avance va apareciendo en el chat y el archivo .html con visor queda en web/GxBrain/docs del environment.",
            "📚 Generating documentation (" + view + ") by section — short requests to the model, no timeout risk. Progress shows up in the chat and the viewer .html file lands in web/GxBrain/docs of the environment.",
            "📚 Gerando a documentação (" + view + ") por seções — pedidos curtos ao modelo, sem risco de timeout. O progresso vai aparecendo no chat e o arquivo .html com visualizador fica em web/GxBrain/docs do ambiente.");

        public static string DocsStartFailed(string language, string exMessage) => Pick(language,
            "No se pudo iniciar la documentación: " + exMessage,
            "Could not start documentation: " + exMessage,
            "Não foi possível iniciar a documentação: " + exMessage);

        // ── GxBrainCoordinator.PanelWiring.cs ─────────────────────────────────

        public static string PhasesRunningWait(string language) => Pick(language,
            "⏳ Plan de fases en ejecución. Espera a que complete antes de enviar un nuevo pedido.",
            "⏳ Phase plan running. Wait for it to finish before sending a new request.",
            "⏳ Plano de fases em execução. Aguarde a conclusão antes de enviar um novo pedido.");

        public static string ConfirmedDocsGeneration(string language, string view, int count) => Pick(language,
            "Confirmó generar el reporte (" + view + ") — " + count + " sección(es) seleccionada(s).",
            "Confirmed generating the report (" + view + ") — " + count + " section(s) selected.",
            "Confirmou gerar o relatório (" + view + ") — " + count + " seção(ões) selecionada(s).");

        public static string ViewNotSpecified(string language) => Pick(language,
            "Vista no especificada.",
            "View not specified.",
            "Visualização não especificada.");

        // ── GxBrainCoordinator.Phases.cs ──────────────────────────────────────

        public static string PhaseHeader(string language, int number, int total, string description) => Pick(language,
            $"<b>═══ FASE {number}/{total} — {description} ═══</b><br><br>",
            $"<b>═══ PHASE {number}/{total} — {description} ═══</b><br><br>",
            $"<b>═══ FASE {number}/{total} — {description} ═══</b><br><br>");

        public static string PhaseErrorHeader(string language, int number, int total) => Pick(language,
            $"<b>═══ FASE {number}/{total} — ERROR ═══</b><br><br>",
            $"<b>═══ PHASE {number}/{total} — ERROR ═══</b><br><br>",
            $"<b>═══ FASE {number}/{total} — ERRO ═══</b><br><br>");

        public static string PhaseFailedNoPlan(string language, int expectedPhaseNumber) => Pick(language,
            $"⚠ Fase {expectedPhaseNumber} no logró un plan completo (falta crear el objeto) ni siquiera en un reintento con sesión nueva. Las fases anteriores ya aplicadas quedan como están (no se revirtió nada). Plan de fases abortado.",
            $"⚠ Phase {expectedPhaseNumber} could not produce a complete plan (missing object creation), even after a retry with a fresh session. Previously applied phases remain as they are (nothing was reverted). Phase plan aborted.",
            $"⚠ A fase {expectedPhaseNumber} não conseguiu um plano completo (falta criar o objeto), mesmo numa nova tentativa com sessão nova. As fases anteriores já aplicadas ficam como estão (nada foi revertido). Plano de fases abortado.");

        public static string PhaseNoActions(string language, int expectedPhaseNumber) => Pick(language,
            $"⚠ Fase {expectedPhaseNumber} no generó acciones, ni siquiera en un reintento con sesión nueva. Las fases anteriores ya aplicadas quedan como están (no se revirtió nada). Plan de fases abortado.",
            $"⚠ Phase {expectedPhaseNumber} did not generate actions, even after a retry with a fresh session. Previously applied phases remain as they are (nothing was reverted). Phase plan aborted.",
            $"⚠ A fase {expectedPhaseNumber} não gerou ações, mesmo numa nova tentativa com sessão nova. As fases anteriores já aplicadas ficam como estão (nada foi revertido). Plano de fases abortado.");

        public static string FooterAutoAdvance(string language) => Pick(language,
            "el sistema avanza solo a la fase siguiente — no hace falta que respondas",
            "the system advances to the next phase on its own — no need to respond",
            "o sistema avança sozinho para a próxima fase — não é necessário responder");

        public static string AllPhasesCompleted(string language) => Pick(language,
            "✓ Todas las fases completadas exitosamente.",
            "✓ All phases completed successfully.",
            "✓ Todas as fases concluídas com sucesso.");

        public static string FooterAutoRetry(string language) => Pick(language,
            "el sistema va a reintentar automáticamente antes de decidir cómo seguir",
            "the system will retry automatically before deciding how to proceed",
            "o sistema vai tentar novamente automaticamente antes de decidir como seguir");

        public static string FooterNeedsUserInput(string language) => Pick(language,
            "el sistema no pudo resolver esta fase solo — responde indicando cómo prefieres continuar",
            "the system couldn't resolve this phase on its own — reply indicating how you'd like to proceed",
            "o sistema não conseguiu resolver esta fase sozinho — responda indicando como prefere continuar");

        public static string PhaseError(string language, int phaseNumber, string exMessage) => Pick(language,
            $"Error en fase {phaseNumber}: {exMessage}. Las fases anteriores ya aplicadas quedan como están (no se revirtió nada).",
            $"Error in phase {phaseNumber}: {exMessage}. Previously applied phases remain as they are (nothing was reverted).",
            $"Erro na fase {phaseNumber}: {exMessage}. As fases anteriores já aplicadas ficam como estão (nada foi revertido).");

        // ── GxBrainLaws (shared) ──────────────────────────────────────────────

        public static string GenericDenialResponse(string language) => Pick(language,
            "No puedo procesar esa solicitud.",
            "I can't process that request.",
            "Não posso processar essa solicitação.");

        // ── GxBrainCoordinator.Plan.cs (protocolo Terminal: validate_plan/apply_plan/fases) ──
        // Los marcadores "=== PARA EL USUARIO ===" / "=== INSTRUCCIÓN INTERNA ===" quedan SIEMPRE
        // en español a propósito: StripInternalInstructionBlock (Chat.cs) busca el literal
        // "INSTRUCCIÓN INTERNA" para cortar ese bloque como red de seguridad — traducir el marcador
        // rompería ese corte. Solo se traduce la prosa que el humano realmente lee.

        public static string ErrorValidatingPlan(string language, string exMessage) => Pick(language,
            "Error validando el plan: " + exMessage,
            "Error validating the plan: " + exMessage,
            "Erro ao validar o plano: " + exMessage);

        public static string NoActionsToValidate(string language) => Pick(language,
            "No recibí acciones para validar. Pasa 'actions' como string de array JSON: [{\"tool\":\"...\",\"parameters\":{...}}].",
            "I didn't receive any actions to validate. Pass 'actions' as a JSON array string: [{\"tool\":\"...\",\"parameters\":{...}}].",
            "Não recebi ações para validar. Passe 'actions' como string de array JSON: [{\"tool\":\"...\",\"parameters\":{...}}].");

        public static string ActionsNotInCurrentPhase(string language, int? phaseIndex, int? totalPhases, string objectNames) => Pick(language,
            $"Ninguna de las acciones corresponde a la fase actual. Fase {phaseIndex}/{totalPhases}: {objectNames}. Llama get_phase_status si no estás seguro.",
            $"None of the actions belong to the current phase. Phase {phaseIndex}/{totalPhases}: {objectNames}. Call get_phase_status if unsure.",
            $"Nenhuma das ações corresponde à fase atual. Fase {phaseIndex}/{totalPhases}: {objectNames}. Chame get_phase_status se não tiver certeza.");

        public static string ApplyInProgress(string language) => Pick(language,
            "Hay una aplicación en curso; espera su resultado antes de validar la siguiente fase.",
            "A plan is being applied; wait for its result before validating the next phase.",
            "Há uma aplicação em andamento; aguarde o resultado antes de validar a próxima fase.");

        public static string PhaseIncomplete(string language, int phaseIndex, string missing) => Pick(language,
            $"La fase {phaseIndex} todavía no está completa. Faltan: {missing}. Inclúyelos en un validate_plan y apply_plan, sin repetir lo ya aplicado.",
            $"Phase {phaseIndex} is not complete yet. Missing: {missing}. Include them in a validate_plan and apply_plan, without repeating what was already applied.",
            $"A fase {phaseIndex} ainda não está completa. Faltam: {missing}. Inclua-os em um validate_plan e apply_plan, sem repetir o que já foi aplicado.");

        public static string MoveTargetMissing(string language, string target) => Pick(language,
            $"La carpeta o módulo destino '{target}' no existe y el plan no lo crea.",
            $"The target folder or module '{target}' does not exist and the plan does not create it.",
            $"A pasta ou módulo de destino '{target}' não existe e o plano não o cria.");

        public static string PlanRejected(string language, string explanation) => Pick(language,
            "PLAN RECHAZADO por la validación de GeneXus.\n" + (explanation ?? "") + "\nCorrige el plan y vuelve a llamar validate_plan.",
            "PLAN REJECTED by GeneXus validation.\n" + (explanation ?? "") + "\nFix the plan and call validate_plan again.",
            "PLANO REJEITADO pela validação do GeneXus.\n" + (explanation ?? "") + "\nCorrija o plano e chame validate_plan novamente.");

        public static string ApprovePlanQuestion(string language) => Pick(language,
            "¿Aprueba la aplicación de este plan?",
            "Do you approve applying this plan?",
            "Você aprova a aplicação deste plano?");

        public static string ApprovePhasePlanQuestion(string language) => Pick(language,
            "¿Aprueba este plan de fases?",
            "Do you approve this phase plan?",
            "Você aprova este plano de fases?");

        public static string WritePipelineNotInitialized(string language) => Pick(language,
            "Pipeline de escritura no inicializado.",
            "Write pipeline not initialized.",
            "Pipeline de escrita não inicializado.");

        public static string NoPlanToApply(string language) => Pick(language,
            "No hay plan para aplicar. Pasa el planId de validate_plan, o 'actions' como array JSON.",
            "There is no plan to apply. Pass the planId from validate_plan, or 'actions' as a JSON array.",
            "Não há plano para aplicar. Passe o planId de validate_plan, ou 'actions' como array JSON.");

        public static string PlanFailedRevalidation(string language, string explanation) => Pick(language,
            "El plan no pasó la revalidación de GeneXus.\n" + (explanation ?? ""),
            "The plan failed GeneXus revalidation.\n" + (explanation ?? ""),
            "O plano não passou na revalidação do GeneXus.\n" + (explanation ?? ""));

        public static string PlanMissingCreateForObject(string language, string objectName = null) => Pick(language,
            $"El plan incluye acciones sobre un objeto que no existe en la KB y este mismo plan no lo crea{NamedObject(objectName)} (falta 'create_object'). No se aplicó nada. Agrega 'create_object' para ese objeto o revisa el nombre.",
            $"The plan includes actions on an object that doesn't exist in the KB and this same plan doesn't create it{NamedObject(objectName)} (missing 'create_object'). Nothing was applied. Add 'create_object' for that object or check the name.",
            $"O plano inclui ações sobre um objeto que não existe na KB e este mesmo plano não o cria{NamedObject(objectName)} (falta 'create_object'). Nada foi aplicado. Adicione 'create_object' para esse objeto ou revise o nome.");

        // ": 'Nombre'" para nombrar el objeto en un mensaje, o vacío si no se conoce.
        private static string NamedObject(string objectName)
            => string.IsNullOrWhiteSpace(objectName) ? string.Empty : $": '{objectName}'";

        public static string PlanAlreadyAppliedBefore(string language, string prevApplied) => Pick(language,
            "Esto ya se aplicó antes, no se volvió a tocar la KB. " + (prevApplied ?? ""),
            "This was already applied before, the KB was not touched again. " + (prevApplied ?? ""),
            "Isso já foi aplicado antes, a KB não foi tocada novamente. " + (prevApplied ?? ""));

        public static string CreateObjectAction(string language) => Pick(language, "CREAR un objeto", "CREATE an object", "CRIAR um objeto");
        public static string ModifyDeleteObjectAction(string language) => Pick(language, "MODIFICAR/BORRAR un objeto", "MODIFY/DELETE an object", "MODIFICAR/EXCLUIR um objeto");

        public static string NotAppliedYetShowPlan(string language, string action, string planId) => Pick(language,
            "No se aplicó todavía. Para " + action + ", muéstrale este plan al usuario en el chat (una tarjeta con Aprobar/Rechazar) y espera su aprobación explícita — nunca lo apliques directamente con apply_plan. planId: " + planId,
            "Not applied yet. To " + action + ", show this plan to the user in the chat (a card with Approve/Reject) and wait for their explicit approval — never apply it directly with apply_plan. planId: " + planId,
            "Ainda não aplicado. Para " + action + ", mostre este plano ao usuário no chat (um cartão com Aprovar/Rejeitar) e aguarde a aprovação explícita — nunca aplique diretamente com apply_plan. planId: " + planId);

        public static string NotAppliedError(string language, string error) => Pick(language,
            "No se aplicó: " + error,
            "Not applied: " + error,
            "Não aplicado: " + error);

        public static string ErrorApplyingPlan(string language, string exMessage) => Pick(language,
            "Error aplicando el plan: " + exMessage,
            "Error applying the plan: " + exMessage,
            "Erro ao aplicar o plano: " + exMessage);

        public static string PhasePlanAlreadyRunning(string language, string origin, int currentIndex, int total) => Pick(language,
            $"Ya hay un plan de fases en curso (origen: {origin}), fase {currentIndex}/{total}. Espera a que termine o cancélalo con abort_phases antes de proponer uno nuevo.",
            $"There is already a phase plan running (origin: {origin}), phase {currentIndex}/{total}. Wait for it to finish or cancel it with abort_phases before proposing a new one.",
            $"Já há um plano de fases em andamento (origem: {origin}), fase {currentIndex}/{total}. Aguarde terminar ou cancele com abort_phases antes de propor um novo.");

        public static string NoPhasesReceived(string language) => Pick(language,
            "No recibí 'phases'. Pásala como string de array JSON: [{\"number\":1,\"description\":\"...\",\"objectNames\":[\"Obj1\"],\"scope\":\"...\"}, ...]. Mínimo 2 fases.",
            "I didn't receive 'phases'. Pass it as a JSON array string: [{\"number\":1,\"description\":\"...\",\"objectNames\":[\"Obj1\"],\"scope\":\"...\"}, ...]. Minimum 2 phases.",
            "Não recebi 'phases'. Passe como string de array JSON: [{\"number\":1,\"description\":\"...\",\"objectNames\":[\"Obj1\"],\"scope\":\"...\"}, ...]. Mínimo de 2 fases.");

        public static string PhasesParseFailed(string language, string exMessage) => Pick(language,
            "No pude parsear 'phases' como array JSON de fases: " + exMessage,
            "I could not parse 'phases' as a JSON array of phases: " + exMessage,
            "Não consegui analisar 'phases' como array JSON de fases: " + exMessage);

        public static string PhasesNeedAtLeastTwo(string language) => Pick(language,
            "El plan de fases necesita al menos 2 fases (si es 1 sola tarea, no hace falta este flujo — usa validate_plan/apply_plan directo).",
            "A phase plan needs at least 2 phases (if it's a single task, this flow isn't needed — use validate_plan/apply_plan directly).",
            "O plano de fases precisa de pelo menos 2 fases (se for uma única tarefa, esse fluxo não é necessário — use validate_plan/apply_plan direto).");

        public static string PhasesNeedDescription(string language) => Pick(language,
            "Cada fase necesita una 'description' no vacía.",
            "Each phase needs a non-empty 'description'.",
            "Cada fase precisa de uma 'description' não vazia.");

        public static string ErrorProposingPhasePlan(string language, string exMessage) => Pick(language,
            "Error proponiendo el plan de fases: " + exMessage,
            "Error proposing the phase plan: " + exMessage,
            "Erro ao propor o plano de fases: " + exMessage);

        public static string PlanIdNotFound(string language) => Pick(language,
            "No encontré ese planId (puede haber expirado o ya haberse confirmado). Vuelve a llamar propose_phases.",
            "I couldn't find that planId (it may have expired or already been confirmed). Call propose_phases again.",
            "Não encontrei esse planId (pode ter expirado ou já ter sido confirmado). Chame propose_phases novamente.");

        public static string PhaseOrchestratorNotInitialized(string language) => Pick(language,
            "Orquestador de fases no inicializado.",
            "Phase orchestrator not initialized.",
            "Orquestrador de fases não inicializado.");

        public static string PhasePlanAlreadyRunningSimple(string language) => Pick(language,
            "Ya hay un plan de fases en curso. Cancélalo con abort_phases antes de confirmar uno nuevo.",
            "There is already a phase plan running. Cancel it with abort_phases before confirming a new one.",
            "Já há um plano de fases em andamento. Cancele com abort_phases antes de confirmar um novo.");

        public static string ErrorConfirmingPhasePlan(string language, string exMessage) => Pick(language,
            "Error confirmando el plan de fases: " + exMessage,
            "Error confirming the phase plan: " + exMessage,
            "Erro ao confirmar o plano de fases: " + exMessage);

        public static string NoPhasePlanRunning(string language) => Pick(language,
            "No hay ningún plan de fases en curso.",
            "There is no phase plan running.",
            "Não há nenhum plano de fases em andamento.");

        public static string ErrorQueryingPhaseStatus(string language, string exMessage) => Pick(language,
            "Error consultando el estado de fases: " + exMessage,
            "Error querying phase status: " + exMessage,
            "Erro ao consultar o status das fases: " + exMessage);

        public static string NoPhasePlanToCancel(string language) => Pick(language,
            "No hay ningún plan de fases en curso para cancelar.",
            "There is no phase plan running to cancel.",
            "Não há nenhum plano de fases em andamento para cancelar.");

        public static string PhasesReverted(string language, int reverted) => Pick(language,
            $"Plan de fases cancelado. Se deshicieron {reverted} cambio(s) de las fases ya aplicadas.",
            $"Phase plan cancelled. {reverted} change(s) from the already-applied phases were undone.",
            $"Plano de fases cancelado. {reverted} alteração(ões) das fases já aplicadas foram desfeitas.");

        public static string PhasesRevertedPartial(string language, int reverted, string pending) => Pick(language,
            $"Plan de fases cancelado. Se deshicieron {reverted} cambio(s), pero NO se pudo deshacer: {pending}. Revísalo en la KB.",
            $"Phase plan cancelled. {reverted} change(s) were undone, but these could NOT be undone: {pending}. Check them in the KB.",
            $"Plano de fases cancelado. {reverted} alteração(ões) foram desfeitas, mas NÃO foi possível desfazer: {pending}. Verifique na KB.");

        public static string ErrorCancellingPhasePlan(string language, string exMessage) => Pick(language,
            "Error cancelando el plan de fases: " + exMessage,
            "Error cancelling the phase plan: " + exMessage,
            "Erro ao cancelar o plano de fases: " + exMessage);

        public static string PhaseStarted(string language, int currentIndex, int total, string description,
            string objectNames, string scope, bool originChat) => Pick(language,
            $"Fase {currentIndex}/{total} iniciada: {description}" +
                (objectNames != null ? $"\nObjetos: {objectNames}" : "") +
                (scope != null ? $"\nAlcance: {scope}" : "") +
                (originChat ? "\n\nGxBrain va a ejecutar esta fase y avanzar solo a las siguientes."
                            : "\n\nTrabaja esta fase con validate_plan/apply_plan. Al aplicar, el sistema avanza solo a la próxima fase."),
            $"Phase {currentIndex}/{total} started: {description}" +
                (objectNames != null ? $"\nObjects: {objectNames}" : "") +
                (scope != null ? $"\nScope: {scope}" : "") +
                (originChat ? "\n\nGxBrain will execute this phase and advance to the next ones on its own."
                            : "\n\nWork this phase with validate_plan/apply_plan. When applied, the system advances to the next phase on its own."),
            $"Fase {currentIndex}/{total} iniciada: {description}" +
                (objectNames != null ? $"\nObjetos: {objectNames}" : "") +
                (scope != null ? $"\nEscopo: {scope}" : "") +
                (originChat ? "\n\nO GxBrain vai executar esta fase e avançar sozinho para as próximas."
                            : "\n\nTrabalhe esta fase com validate_plan/apply_plan. Ao aplicar, o sistema avança sozinho para a próxima fase."));

        // FormatProposedPhasesText / FormatAutoPhasesText (prosa dentro de "PARA EL USUARIO")
        public static string PhasesAutoDivided(string language, int objects, int phases) => Pick(language,
            $"Tu pedido toca {objects} objetos — GxBrain lo dividió en {phases} fase(s), igual que hace el Chat:",
            $"Your request touches {objects} objects — GxBrain split it into {phases} phase(s), same as the Chat does:",
            $"Seu pedido toca {objects} objetos — o GxBrain o dividiu em {phases} fase(s), assim como faz o Chat:");

        public static string PhasesPlanOf(string language, int count) => Pick(language,
            $"Plan de {count} fase(s):",
            $"Plan of {count} phase(s):",
            $"Plano de {count} fase(s):");

        // DescribePhaseState
        public static string PhaseStateHeader(string language, string origin) => Pick(language,
            $"=== Estado de fases (origen: {origin ?? "?"}) ===",
            $"=== Phase status (origin: {origin ?? "?"}) ===",
            $"=== Status das fases (origem: {origin ?? "?"}) ===");

        public static string PhaseStateLine(string language, int currentIndex, int total, string description) => Pick(language,
            $"Fase {currentIndex}/{total}: {description}",
            $"Phase {currentIndex}/{total}: {description}",
            $"Fase {currentIndex}/{total}: {description}");

        public static string PhaseObjectsLabel(string language) => Pick(language, "Objetos de esta fase: ", "Objects in this phase: ", "Objetos desta fase: ");
        public static string PhaseScopeLabel(string language) => Pick(language, "Alcance: ", "Scope: ", "Escopo: ");

        // DescribeActionFriendly / DescribeAction (etiquetas de acción en el resumen del plan)
        public static string ModifyObjectLabel(string language, string objectName) => Pick(language,
            "Modificar " + objectName, "Modify " + objectName, "Modificar " + objectName);

        public static string GenericActionLabel(string language) => Pick(language, "Acción", "Action", "Ação");

        public static string PartLabel(string language, string rawPart) => Pick(language,
            rawPart == "SourcePart" ? "código" : rawPart == "RulesPart" ? "reglas y parámetros" : rawPart == "VariablesPart" ? "variables" : rawPart,
            rawPart == "SourcePart" ? "code" : rawPart == "RulesPart" ? "rules and parameters" : rawPart == "VariablesPart" ? "variables" : rawPart,
            rawPart == "SourcePart" ? "código" : rawPart == "RulesPart" ? "regras e parâmetros" : rawPart == "VariablesPart" ? "variáveis" : rawPart);

        public static string EventLabel(string language, object eventName) => Pick(language,
            " (evento " + eventName + ")", " (event " + eventName + ")", " (evento " + eventName + ")");

        // ── ResolvePlanActionsForChat / ApplyPlanCore / ShowDiffBlocking (Plan.cs) ───────────

        public static string PlanAlreadyExecutedOrExpired(string language) => Pick(language,
            "El plan ya fue ejecutado o expiró. El LLM interpretó tu pedido como ya resuelto. Usa el botón Nueva Conversación y reenvía el pedido.",
            "The plan was already executed or expired. The LLM interpreted your request as already resolved. Use the New Conversation button and resend the request.",
            "O plano já foi executado ou expirou. O LLM interpretou seu pedido como já resolvido. Use o botão Nova Conversa e reenvie o pedido.");

        public static string PlanFailedValidation(string language, string explanation) => Pick(language,
            "El plan no pasó la validación de GeneXus.\n" + (explanation ?? ""),
            "The plan failed GeneXus validation.\n" + (explanation ?? ""),
            "O plano não passou na validação do GeneXus.\n" + (explanation ?? ""));

        public static string ReadOnlyModeActiveDisable(string language) => Pick(language,
            "Modo solo lectura activado. Desactívalo en Configuración para aplicar cambios.",
            "Read-only mode is active. Disable it in Settings to apply changes.",
            "Modo somente leitura ativado. Desative-o nas Configurações para aplicar mudanças.");

        // apply_plan de un cliente externo (terminal) con solo lectura: cómo desactivarlo y que el plan sigue vivo.
        public static string ReadOnlyKeepsPlan(string language, string planId) => Pick(language,
            "No se aplicó: modo solo lectura activado. No se ejecutó nada. Para desactivarlo, solo si el usuario lo pide, ejecutar en la terminal: " +
            ".\\gxbrain.cmd config set readonly false en PowerShell (gxbrain config set readonly false en cmd), desde la carpeta web de la KB (se confirma en GeneXus). Después reintenta apply_plan" +
            (planId == null ? "." : " con el mismo planId (" + planId + "); no hace falta volver a validar."),
            "Not applied: read-only mode is active. Nothing was executed. To disable it, only if the user asks, run in the terminal: " +
            ".\\gxbrain.cmd config set readonly false in PowerShell (gxbrain config set readonly false in cmd), from the KB web folder (confirmed in GeneXus). Then retry apply_plan" +
            (planId == null ? "." : " with the same planId (" + planId + "); no need to validate again."),
            "Não aplicado: modo somente leitura ativado. Nada foi executado. Para desativá-lo, somente se o usuário pedir, executar no terminal: " +
            ".\\gxbrain.cmd config set readonly false no PowerShell (gxbrain config set readonly false no cmd), a partir da pasta web da KB (confirma-se no GeneXus). Depois tente apply_plan novamente" +
            (planId == null ? "." : " com o mesmo planId (" + planId + "); não é preciso validar de novo."));

        public static string ReadOnlyModeActive(string language) => Pick(language,
            "Modo solo lectura activado.",
            "Read-only mode is active.",
            "Modo somente leitura ativado.");

        public static string NoActionsToApply(string language) => Pick(language,
            "Sin acciones para aplicar.",
            "No actions to apply.",
            "Sem ações para aplicar.");

        public static string PlanMissingCreateShort(string language, string objectName = null) => Pick(language,
            $"El plan incluye acciones sobre un objeto que no existe en la KB y este mismo plan no lo crea{NamedObject(objectName)} (falta 'create_object').",
            $"The plan includes actions on an object that doesn't exist in the KB and this same plan doesn't create it{NamedObject(objectName)} (missing 'create_object').",
            $"O plano inclui ações sobre um objeto que não existe na KB e este mesmo plano não o cria{NamedObject(objectName)} (falta 'create_object').");

        public static string CreatedTools(string language, string tools) => Pick(language,
            "Creado: " + tools, "Created: " + tools, "Criado: " + tools);

        public static string ChangesApplied(string language) => Pick(language,
            "Cambios aplicados.", "Changes applied.", "Mudanças aplicadas.");

        // Textos de los bloques de acción de GxBrain (GxBrainBlocks.Action).
        public static string ValidatedAgainstGx(string language) => Pick(language,
            "validé el plan contra GeneXus", "plan validated against GeneXus", "plano validado contra o GeneXus");

        public static string PlanValidatedStep(string language, int actions, double seconds) => Pick(language,
            $"{actions} acciones validadas · 0 errores · {seconds:0} s",
            $"{actions} actions validated · 0 errors · {seconds:0} s",
            $"{actions} ações validadas · 0 erros · {seconds:0} s");

        public static string WroteToKb(string language) => Pick(language,
            "escribí en la KB", "written to the KB", "escrito na KB");

        public static string ReviewNotesTitle(string language) => Pick(language,
            "AVISO — revisión de la KB (no lo causa este plan):",
            "NOTICE — KB review (not caused by this plan):",
            "AVISO — revisão da KB (não é causado por este plano):");

        // Informe de un plan aplicado objeto por objeto (PlanApplyReport).
        public static string AppliedObjectsList(string language, Tools.TouchedTargets targets) =>
            NamedTargets(language, targets, int.MaxValue);

        public static string RejectedObjectsList(string language, System.Collections.Generic.IList<string> objects) => Pick(language,
            $"rechazado(s) por el usuario, sin cambios: {string.Join(" · ", objects)}",
            $"rejected by the user, unchanged: {string.Join(" · ", objects)}",
            $"rejeitado(s) pelo usuário, sem mudanças: {string.Join(" · ", objects)}");

        public static string FailedObject(string language, string name, string error) => Pick(language,
            $"no se aplicó {name}: {error}", $"{name} not applied: {error}", $"{name} não foi aplicado: {error}");

        public static string AppliedObjectsStep(string language, Tools.TouchedTargets targets, double seconds) =>
            $"{NamedTargets(language, targets, 8)} · {seconds:0} s";

        // «N objeto(s): A · B · M atributo(s): X». Cada grupo se recorta a 'max' nombres; el número es el total.
        private static string NamedTargets(string language, Tools.TouchedTargets targets, int max)
        {
            var groups = new System.Collections.Generic.List<string>();
            if (targets.Objects.Count > 0 || targets.Attributes.Count == 0)
                groups.Add($"{ObjectsCounted(language, targets.Objects.Count)}: {Names(targets.Objects, max)}");
            if (targets.Attributes.Count > 0)
                groups.Add($"{AttributesCounted(language, targets.Attributes.Count)}: {Names(targets.Attributes, max)}");
            return string.Join(" · ", groups);
        }

        private static string Names(System.Collections.Generic.IList<string> names, int max) =>
            string.Join(" · ", names.Take(max)) + (names.Count > max ? " …" : "");

        /// <summary>Cantidades sin nombres: «N objeto(s)», «M atributo(s)» o las dos.</summary>
        public static string CountedTargets(string language, int objects, int attributes)
        {
            if (attributes == 0) return ObjectsCounted(language, objects);
            if (objects == 0) return AttributesCounted(language, attributes);
            return ObjectsCounted(language, objects) + Pick(language, " y ", " and ", " e ")
                + AttributesCounted(language, attributes);
        }

        private static string ObjectsCounted(string language, int count) => Pick(language,
            $"{count} objeto(s)", $"{count} object(s)", $"{count} objeto(s)");

        private static string AttributesCounted(string language, int count) => Pick(language,
            $"{count} atributo(s)", $"{count} attribute(s)", $"{count} atributo(s)");

        public static string DiffAlreadyPending(string language) => Pick(language,
            "Ya hay una ventana de diff pendiente. Resuelve esa antes de continuar.",
            "There is already a pending diff window. Resolve that one before continuing.",
            "Já há uma janela de diff pendente. Resolva essa antes de continuar.");

        public static string UserApprovedDiff(string language, string tools) => Pick(language,
            "El usuario aprobó el diff. Cambios aplicados: " + tools,
            "The user approved the diff. Changes applied: " + tools,
            "O usuário aprovou o diff. Mudanças aplicadas: " + tools);

        public static string ChangesAppliedCheck(string language, string tools) => Pick(language,
            "✓ Cambios aplicados: " + tools,
            "✓ Changes applied: " + tools,
            "✓ Mudanças aplicadas: " + tools);

        public static string ErrorApplyingCross(string language, string error) => Pick(language,
            "✗ Error al aplicar: " + error,
            "✗ Error applying: " + error,
            "✗ Erro ao aplicar: " + error);

        public static string RolledBackSuffix(string language) => Pick(language, " (revertido)", " (rolled back)", " (revertido)");

        public static string UserRejectedDiff(string language) => Pick(language,
            "El usuario rechazó el diff. No se modificó nada en la KB.",
            "The user rejected the diff. Nothing was modified in the KB.",
            "O usuário rejeitou o diff. Nada foi modificado na KB.");

        public static string ChangesRejected(string language) => Pick(language,
            "Cambios rechazados — no se modificó nada.",
            "Changes rejected — nothing was modified.",
            "Mudanças rejeitadas — nada foi modificado.");

        public static string CouldNotOpenDiff(string language, string exMessage) => Pick(language,
            "No se pudo abrir el diff: " + exMessage,
            "Could not open the diff: " + exMessage,
            "Não foi possível abrir o diff: " + exMessage);

        public static string NoDiffResult(string language) => Pick(language,
            "Sin resultado del diff.", "No diff result.", "Sem resultado do diff.");

        public static string UnknownError(string language) => Pick(language, "error desconocido", "unknown error", "erro desconhecido");

        public static string PlanApplied(string language) => Pick(language, "Plan aplicado.", "Plan applied.", "Plano aplicado.");

        public static string ApplyChangesOf(string language, string objName, string objType) => Pick(language,
            "Aplicar los cambios de " + objName + (string.IsNullOrEmpty(objType) ? "" : " (" + objType + ")"),
            "Apply the changes to " + objName + (string.IsNullOrEmpty(objType) ? "" : " (" + objType + ")"),
            "Aplicar as mudanças de " + objName + (string.IsNullOrEmpty(objType) ? "" : " (" + objType + ")"));

        public static string OnlyObject(string language, string objName) => Pick(language,
            "Solo " + objName, "Only " + objName, "Somente " + objName);

        public static string ObjectsLabel(string language) => Pick(language, "objetos", "objects", "objetos");

        // ── ContextService (cortex) — mensajes de progreso al armar/refrescar el contexto ──
        public static string BuildingContext(string language) => Pick(language, "Generando contexto…", "Generating context…", "Gerando contexto…");
        public static string BuildingManifest(string language) => Pick(language, "Armando mapa global (manifest)", "Building global map (manifest)", "Montando mapa global (manifest)");
        public static string BuildingInventory(string language) => Pick(language, "Armando inventario", "Building inventory", "Montando inventário");
        public static string BuildingRelations(string language) => Pick(language, "Armando relaciones", "Building relations", "Montando relações");
        public static string ContextBuilt(string language) => Pick(language, "Contexto generado", "Context generated", "Contexto gerado");
        public static string RefreshingContext(string language) => Pick(language, "Actualizando contexto…", "Refreshing context…", "Atualizando contexto…");
        public static string ContextRefreshed(string language) => Pick(language, "Contexto actualizado", "Context refreshed", "Contexto atualizado");
        public static string ContextReady(string language) => Pick(language, "Contexto listo.", "Context ready.", "Contexto pronto.");
        public static string AutoRefreshContextUpdated(string language, int added, int removed, int modified) => Pick(language,
            $"Contexto actualizado: +{added} / -{removed} / ~{modified}",
            $"Context updated: +{added} / -{removed} / ~{modified}",
            $"Contexto atualizado: +{added} / -{removed} / ~{modified}");

        public static string ContextCancelledTimeout(string language) => Pick(language,
            "Contexto cancelado por tiempo límite.", "Context cancelled due to time limit.", "Contexto cancelado por limite de tempo.");

        // ── Solo lectura (L1): aviso, pregunta y revisión de la guía ─────────

        /// <summary>Aviso de solo lectura: se lee y se guía, no se escribe nada en la KB.</summary>
        public static string ReadOnlyNotice(string language) => Pick(language,
            "Solo lectura está activado: puedo leer tu KB, diseñar el plan completo y guiarte paso a paso, pero no escribo nada en ella.",
            "Read-only is on: I can read your KB, design the full plan and guide you step by step, but I write nothing to it.",
            "Somente leitura está ativado: posso ler sua KB, desenhar o plano completo e guiá-lo passo a passo, mas não escrevo nada nela.");

        /// <summary>Pregunta única: seguir guiado o desactivar solo lectura con la opción de la terminal.</summary>
        public static string ReadOnlyQuestion(string language) => Pick(language,
            "¿Seguimos guiado (yo te doy los pasos y tú los haces en GeneXus) o desactivamos solo lectura con `.\\gxbrain.cmd config set readonly false` (se confirma en GeneXus)?",
            "Shall we continue guided (I give you the steps and you do them in GeneXus) or turn read-only off with `.\\gxbrain.cmd config set readonly false` (confirmed in GeneXus)?",
            "Seguimos guiados (eu lhe dou os passos e você os faz no GeneXus) ou desativamos somente leitura com `.\\gxbrain.cmd config set readonly false` (confirmado no GeneXus)?");

        /// <summary>Encabezado de la guía: lo revisado está leído de la KB, GeneXus no lo compiló.</summary>
        public static string GuideReviewNote(string language) => Pick(language,
            "Revisado leyendo la KB; GeneXus todavía no lo compiló.",
            "Checked by reading the KB; GeneXus has not compiled it yet.",
            "Verificado lendo a KB; o GeneXus ainda não o compilou.");

        /// <summary>Cierre de la guía: el usuario avisa cuando termina.</summary>
        public static string GuideAskForReview(string language) => Pick(language,
            "Avísame cuando termines y lo reviso.",
            "Tell me when you are done and I will review it.",
            "Avise-me quando terminar e eu reviso.");

        /// <summary>Revisión completa: todo lo del plan está en la KB.</summary>
        public static string ReviewComplete(string language) => Pick(language,
            "Revisión completa: todo lo del plan está en la KB.",
            "Review complete: everything in the plan is in the KB.",
            "Revisão completa: tudo do plano está na KB.");

        /// <summary>Revisión con pendientes: <paramref name="missing"/> comprobaciones fallan.</summary>
        public static string ReviewPending(string language, int missing) => Pick(language,
            $"Revisión con pendientes: faltan {missing} comprobaciones.",
            $"Review with pending items: {missing} checks are missing.",
            $"Revisão com pendências: faltam {missing} verificações.");
    }

}
