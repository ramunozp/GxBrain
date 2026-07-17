using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    public interface ILlmRunner
    {
        LlmResponse Run(LlmRunOptions options, string promptText);
    }
}
