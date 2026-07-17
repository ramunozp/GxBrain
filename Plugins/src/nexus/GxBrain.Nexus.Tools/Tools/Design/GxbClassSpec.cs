namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>Una clase GxBrain del DSO: nombre, control, rol, uso y cuerpo en lenguaje DSO (con $tokens).</summary>
    public class GxbClassSpec
    {
        public string Name { get; set; }
        public string ControlType { get; set; }
        public string Role { get; set; }
        public string Usage { get; set; }
        public string Region { get; set; }
        /// <summary>Propiedades del estilo en lenguaje DSO (separadas por ';'), con referencias $grupo.token.</summary>
        public string DsoBody { get; set; }
    }
}
