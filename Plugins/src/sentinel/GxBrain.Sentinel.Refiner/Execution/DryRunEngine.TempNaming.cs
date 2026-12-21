using System;

namespace GxBrain.Sentinel.Execution
{
    // Nombres temporales del DryRun respetando el límite de longitud de la KB — ver TempNameBuilder.
    public partial class DryRunEngine
    {
        // Límite máximo de longitud de nombre de la KB activa por tipo de nombre: "object", "table" o
        // "attribute" (SignificantObject/Table/AttributeNameLength, leídos del modelo en cada llamada,
        // nunca cacheados). Lo inyecta el coordinador; si no se asigna (o falla) se usa el default de
        // GeneXus (30).
        public Func<string, int> NameLimitProvider { get; set; }

        private const int DefaultNameLimit = 30;

        private int GetNameLimit(string kind)
        {
            try
            {
                var provider = NameLimitProvider;
                if (provider != null)
                {
                    int v = provider(kind);
                    if (v > 0) return v;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] No se pudo leer el límite de nombre '{kind}' de la KB: {ex.Message}. Se usa {DefaultNameLimit}.");
            }
            return DefaultNameLimit;
        }

        // Nombre temporal de un OBJETO. Transaction/Table usan el límite de tablas, y la Transaction
        // además crea el atributo llave "{temp}Id" (límite de atributos) → se reservan 2 caracteres.
        // Tipo desconocido (null/vacío): se asume el caso más estricto (reserva de "Id").
        private string TempObjectName(string realName, string objType)
        {
            bool isTrn = string.IsNullOrWhiteSpace(objType)
                || objType.IndexOf("Transaction", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isTable = isTrn || string.Equals(objType, "Table", StringComparison.OrdinalIgnoreCase);
            int limit = GetNameLimit(isTable ? "table" : "object");
            if (isTrn) limit = Math.Min(limit, GetNameLimit("attribute"));
            return TempNameBuilder.Build(realName, limit, isTrn ? 2 : 0);
        }

        // Dos nombres reales distintos que terminen con el mismo temporal (hash colisionando) se
        // pisarían en la KB: improbable (6 caracteres base36 sobre el nombre completo) pero se avisa.
        private static void WarnOnDuplicateTempNames(System.Collections.Generic.Dictionary<string, string> map, string what)
        {
            var seen = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in map)
            {
                if (seen.TryGetValue(kv.Value, out var other))
                    Log.Warn($"[DryRun] Colisión de nombres temporales ({what}): '{other}' y '{kv.Key}' → '{kv.Value}'.");
                else
                    seen[kv.Value] = kv.Key;
            }
        }

        // Nombre temporal de un ATRIBUTO creado por el plan.
        private string TempAttrName(string realName) =>
            TempNameBuilder.Build(realName, GetNameLimit("attribute"));
    }
}
