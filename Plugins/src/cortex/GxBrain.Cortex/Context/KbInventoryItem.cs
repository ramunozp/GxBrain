namespace GxBrain.Cortex.Context
{
    /// <summary>Ítem del inventario plano de la KB: nombre + tipo + módulo.</summary>
    public class KbInventoryItem
    {
        public string Name { get; }
        public string Type { get; }
        public string Module { get; }

        public KbInventoryItem(string name, string type, string module)
        {
            Name = name;
            Type = type;
            Module = module;
        }
    }
}
