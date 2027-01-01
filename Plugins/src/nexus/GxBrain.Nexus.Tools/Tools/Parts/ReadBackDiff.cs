using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>Acumula las diferencias campo a campo entre lo pedido y lo releído tras guardar.</summary>
    public sealed class ReadBackDiff
    {
        private readonly List<string> _diffs = new List<string>();

        /// <summary>'secret' omite los valores del mensaje (contraseñas).</summary>
        public ReadBackDiff Add(string field, object expected, object actual, bool secret = false)
        {
            if (!PropertyReadBack.Matches(expected, actual))
                _diffs.Add(secret
                    ? $"{field}: el valor guardado no es el pedido"
                    : $"{field}: se pidió '{expected}', quedó '{actual}'");
            return this;
        }

        /// <summary>Agrega un problema ya redactado; null no agrega nada.</summary>
        public ReadBackDiff Note(string problem)
        {
            if (problem != null) _diffs.Add(problem);
            return this;
        }

        /// <summary>Las diferencias, o null si todo coincide.</summary>
        public string Result => _diffs.Count == 0 ? null : string.Join("; ", _diffs);

        public static string FailMessage(string what, string diff, bool? reverted)
        {
            var message = $"No se guardó como se pidió {what}: {diff}.";
            if (reverted == true) return message + " Se revirtió el cambio.";
            if (reverted == false) return message + " No se pudo revertir el cambio: revisa el objeto.";
            return message;
        }
    }
}
