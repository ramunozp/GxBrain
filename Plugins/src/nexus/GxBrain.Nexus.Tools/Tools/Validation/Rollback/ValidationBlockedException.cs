using System;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>La validación no puede hacerse ahora: el mensaje es para el usuario, el plan no se corrige.</summary>
    public sealed class ValidationBlockedException : Exception
    {
        public ValidationBlockedException(string message) : base(message) { }
    }
}
