using Artech.Genexus.Common;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>Valores de un atributo global antes de modificarlo, para poder devolverlos.</summary>
    internal sealed class AttributeSnapshot
    {
        private readonly Artech.Genexus.Common.Objects.Attribute _attribute;
        private readonly eDBType _type;
        private readonly int _length;
        private readonly int _decimals;
        private readonly bool _autonumber;

        public AttributeSnapshot(Artech.Genexus.Common.Objects.Attribute attribute)
        {
            _attribute = attribute;
            _type = attribute.Type;
            _length = attribute.Length;
            _decimals = attribute.Decimals;
            _autonumber = attribute.GetPropertyValue<bool>(AutonumberRule.PropertyName);
        }

        /// <summary>Repone en memoria los valores previos, sin grabar.</summary>
        public void Apply()
        {
            if (_attribute.Type != _type) _attribute.Type = _type;
            if (_attribute.Length != _length) _attribute.Length = _length;
            if (_attribute.Decimals != _decimals) _attribute.Decimals = _decimals;
            if (_attribute.GetPropertyValue<bool>(AutonumberRule.PropertyName) != _autonumber)
                _attribute.SetPropertyValue(AutonumberRule.PropertyName, _autonumber);
        }

        /// <summary>Repone los valores previos y graba el atributo.</summary>
        public void Restore()
        {
            Apply();
            // El setter de Type no marca el objeto como modificado.
            _attribute.Dirty = true;
            _attribute.Save();
        }
    }
}
