using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Xpz
{
    internal static class XpzFileReader
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(XpzFileReader));

        internal static List<XpzObjectEntry> ReadObjects(string filePath)
        {
            var result = new List<XpzObjectEntry>();

            if (!File.Exists(filePath))
            {
                Log.Warn($"Archivo XPZ no encontrado: {filePath}");
                return result;
            }

            try
            {
                using (var zip = ZipFile.OpenRead(filePath))
                {
                    var xmlEntry = zip.Entries
                        .Where(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(e => e.Length)
                        .FirstOrDefault();

                    if (xmlEntry == null)
                    {
                        Log.Warn($"No se encontró entrada XML en {filePath}.");
                        return result;
                    }

                    Log.Debug($"Parseando entrada XML '{xmlEntry.Name}' en XPZ.");

                    using (var stream = xmlEntry.Open())
                    {
                        var doc = XDocument.Load(stream);
                        ParseObjects(doc, result);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Error leyendo XPZ '{filePath}'.", ex);
                throw;
            }

            Log.Info($"XpzFileReader: {result.Count} objetos encontrados en '{Path.GetFileName(filePath)}'.");
            return result;
        }

        private static void ParseObjects(XDocument doc, List<XpzObjectEntry> result)
        {
            if (doc?.Root == null) return;

            foreach (var element in doc.Root.Descendants("Object"))
            {
                var name = element.Attribute("name")?.Value
                        ?? element.Attribute("Name")?.Value
                        ?? element.Element("ObjectName")?.Value
                        ?? element.Element("Name")?.Value;

                var type = element.Attribute("type")?.Value
                        ?? element.Attribute("Type")?.Value
                        ?? element.Attribute("objtype")?.Value;

                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(type))
                    result.Add(new XpzObjectEntry { Name = name.Trim(), Type = type.Trim() });
            }
        }
    }

    internal class XpzObjectEntry
    {
        public string Name { get; set; }
        public string Type { get; set; }
    }
}
