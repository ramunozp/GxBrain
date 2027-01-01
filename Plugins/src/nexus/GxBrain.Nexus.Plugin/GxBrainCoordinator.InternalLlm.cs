namespace GxBrain.Nexus.Plugin
{
    // Si este build tiene motor LLM interno (opencode serve para el chat del panel, la documentación y los
    // agentes autónomos). GeneXus 16 no tiene panel: el único modelo es el del cliente externo (Claude Code,
    // opencode TUI u otro), así que no se arma ningún motor interno.
    public partial class GxBrainCoordinator
    {
#if GX16
        internal const bool HasInternalLlm = false;
#else
        internal const bool HasInternalLlm = true;
#endif
    }
}
