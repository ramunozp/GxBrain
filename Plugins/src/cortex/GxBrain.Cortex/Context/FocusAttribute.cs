namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Un atributo del objeto en foco: nombre, tipo de dato formateado y rol (PK/FK).
    /// <see cref="ForeignKeyTarget"/> = transacción/tabla a la que apunta el FK (null si no aplica).
    /// </summary>
    public sealed class FocusAttribute
    {
        public string Name { get; }
        public string DataType { get; }
        public bool IsPrimaryKey { get; }
        public bool IsForeignKey { get; }
        public string ForeignKeyTarget { get; }

        public FocusAttribute(string name, string dataType, bool isPrimaryKey,
            bool isForeignKey, string foreignKeyTarget = null)
        {
            Name = name;
            DataType = dataType;
            IsPrimaryKey = isPrimaryKey;
            IsForeignKey = isForeignKey;
            ForeignKeyTarget = foreignKeyTarget;
        }
    }
}
