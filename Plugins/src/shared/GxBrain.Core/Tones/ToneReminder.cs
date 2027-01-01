using GxBrain.Core.Localization;

namespace GxBrain.Core.Tones
{
    /// <summary>
    /// Recordatorio corto del tono activo para el modelo: get_context se pide una sola vez por pedido y,
    /// en pedidos largos, el tono se pierde. Lógica pura.
    /// </summary>
    public static class ToneReminder
    {
        /// <summary>null = no corresponde recordar nada (sin tono, tono default o id desconocido).</summary>
        public static string For(string toneId, string language)
        {
            if (string.IsNullOrWhiteSpace(toneId)) return null;
            var tone = ToneLibrary.Get(toneId);
            // Get cae al default ante un id desconocido: tampoco se recuerda.
            return tone.Id == "default" ? null : Msg.ActiveToneReminder(language, tone.DisplayName);
        }
    }
}
