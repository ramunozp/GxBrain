using System;

namespace GxBrain.Nexus.Plugin
{
    /// <summary>
    /// Foto tomada al terminar de validar un plan. Mientras no haya escrituras posteriores en la KB
    /// y no venza el plazo, apply_plan puede ejecutar las acciones validadas sin revalidar.
    /// </summary>
    public sealed class ValidatedPlanFreshness
    {
        public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

        public long CapturedWriteCount { get; }
        public DateTime CapturedUtc { get; }

        public ValidatedPlanFreshness(long capturedWriteCount, DateTime capturedUtc)
        {
            CapturedWriteCount = capturedWriteCount;
            CapturedUtc = capturedUtc;
        }

        public bool IsFresh(long currentWriteCount, DateTime nowUtc) => StaleReason(currentWriteCount, nowUtc) == null;

        /// <summary>null = sigue vigente; si no, el motivo por el que hay que revalidar.</summary>
        public string StaleReason(long currentWriteCount, DateTime nowUtc)
        {
            if (currentWriteCount != CapturedWriteCount) return "hubo escrituras en la KB después de validar";
            if (nowUtc - CapturedUtc >= MaxAge) return "la validación venció";
            return null;
        }
    }
}
