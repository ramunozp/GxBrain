namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Entrada del snapshot de contexto de la KB: identifica un objeto por nombre y tipo,
    /// y guarda su <see cref="Signature"/> (hash del estado relevante) para comparar versiones.
    /// </summary>
    public class KbContextEntry
    {
        public string Name { get; }
        public string Module { get; }
        public string Type { get; }
        public string Signature { get; }

        // Identidad real del objeto para comparar/indexar (ContextDiff): GeneXus permite dos objetos
        // con el mismo nombre SIMPLE en módulos distintos (ej. Modulo1.ABC y Modulo2.ABC son objetos
        // DIFERENTES) — Name solo no alcanza como clave única. Bug real, reproducido: un
        // Dictionary/ToDictionary por Name tiraba "An item with the same key has already been added"
        // apenas dos objetos de módulos distintos compartían nombre simple.
        public string Key => string.IsNullOrEmpty(Module) ? Name : Module + "." + Name;

        public KbContextEntry(string name, string module, string type, string signature)
        {
            Name = name;
            Module = module;
            Type = type;
            Signature = signature;
        }
    }
}
