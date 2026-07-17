using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Persiste/lee el snapshot del contexto en disco (para el diff del refresh). I/O puro — testeable
    /// con un directorio temporal.
    /// </summary>
    public class ContextStore
    {
        private readonly string _dir;

        public ContextStore(string dir)
        {
            _dir = dir;
        }

        private string SnapshotPath  => Path.Combine(_dir, "context-snapshot.json");
        private string ManifestPath  => Path.Combine(_dir, "kb-manifest.json");
        private string InventoryPath => Path.Combine(_dir, "kb-inventory.json");
        private string RelationsPath => Path.Combine(_dir, "kb-relations.json");

        public bool HasSnapshot()  => File.Exists(SnapshotPath);
        public bool HasManifest()  => File.Exists(ManifestPath);
        public bool HasInventory() => File.Exists(InventoryPath);
        public bool HasRelations() => File.Exists(RelationsPath);

        public void SaveManifest(KbManifest manifest)
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(ManifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented));
        }

        public void SaveInventory(IReadOnlyList<KbInventoryItem> inventory)
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(InventoryPath, JsonConvert.SerializeObject(inventory, Formatting.Indented));
        }

        public void SaveRelations(RelationData relations)
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(RelationsPath, JsonConvert.SerializeObject(relations, Formatting.Indented));
        }

        public void SaveSnapshot(IReadOnlyList<KbContextEntry> entries)
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(SnapshotPath, JsonConvert.SerializeObject(entries, Formatting.Indented));
        }

        public IReadOnlyList<KbContextEntry> LoadSnapshot()
        {
            if (!File.Exists(SnapshotPath)) return new List<KbContextEntry>();
            return JsonConvert.DeserializeObject<List<KbContextEntry>>(File.ReadAllText(SnapshotPath))
                   ?? new List<KbContextEntry>();
        }
    }
}
