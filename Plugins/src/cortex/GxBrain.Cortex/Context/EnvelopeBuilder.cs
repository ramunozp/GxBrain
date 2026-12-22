using System.Collections.Generic;
using System.Text;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Arma el <see cref="ContextEnvelope"/> a partir de las secciones: ensambla el markdown final
    /// (lo que recibe el LLM) y calcula la metadata por sección (bytes/present) + totales. Lógica pura.
    /// </summary>
    public static class EnvelopeBuilder
    {
        public static ContextEnvelope Build(string detectedObject, ContextAssemblyInput input)
        {
            input = input ?? new ContextAssemblyInput();
            var markdown = ContextAssembler.Assemble(input);
            var stableMarkdown = ContextAssembler.AssembleStable(input);
            var freshMarkdown = ContextAssembler.AssembleFresh(input);

            var sections = new List<ContextSection>
            {
                Section("law",           input.SystemPrompt),
                Section("kbMap",         input.KbManifestSummary),
                Section("universalRag",  input.UniversalRag),
                Section("universalSkill",input.UniversalSkill),
                Section("rag",           input.Rag),
                Section("typeSkill",     input.TypeSkill),
                Section("phaseObjectsRag", input.PhaseObjectsRag),
                Section("mentionedRag",  input.MentionedRag),
                Section("mentionedSkill", input.MentionedSkill),
                Section("sdtDefinitions",input.SdtDefinitions),
                Section("learnedErrors", input.LearnedErrors),
                Section("objectContent", input.ObjectContent),
                Section("patternContext", input.PatternContext),
                Section("history",       input.History)
            };

            int totalBytes = Bytes(markdown);
            int tokens = TokenEstimator.Estimate(markdown);
            return new ContextEnvelope(detectedObject, totalBytes, tokens, sections, markdown, stableMarkdown, freshMarkdown);
        }

        private static ContextSection Section(string name, string text)
            => new ContextSection(name, Bytes(text), !string.IsNullOrWhiteSpace(text));

        private static int Bytes(string text)
            => string.IsNullOrEmpty(text) ? 0 : Encoding.UTF8.GetByteCount(text);
    }
}
