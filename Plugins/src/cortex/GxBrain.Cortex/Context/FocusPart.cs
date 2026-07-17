namespace GxBrain.Cortex.Context
{
    /// <summary>Una part del objeto en foco (Rules, Events, Variables, Source, Form...) ya como texto.</summary>
    public sealed class FocusPart
    {
        public string Title { get; }
        public string Content { get; }

        public FocusPart(string title, string content)
        {
            Title = title;
            Content = content;
        }
    }
}
