namespace GxBrain.Core.Guided
{
    /// <summary>
    /// Una comprobación que se puede hacer leyendo la KB. Los campos son datos para el lector, no texto para el usuario.
    /// </summary>
    public sealed class GuidedCheck
    {
        /// <summary>Tipo de comprobación: object_exists, attribute_in_transaction, level_in_transaction, variable_exists, property_value, code_in_part, event_present, index_exists, subtype_in_group.</summary>
        public string Kind { get; set; }

        /// <summary>Tipo del objeto a leer (SDK: Module, Domain, Transaction, Group, Procedure, WebPanel, Attribute...).</summary>
        public string ObjectType { get; set; }

        /// <summary>Objeto a leer (transacción, procedimiento, grupo...).</summary>
        public string ObjectName { get; set; }

        /// <summary>Elemento dentro del objeto: atributo, variable, nivel, índice, subtipo o evento.</summary>
        public string Target { get; set; }

        /// <summary>Dato extra: nivel, parte de código o propiedad.</summary>
        public string Detail { get; set; }

        /// <summary>Dato esperado: valor de la propiedad, contenido de la parte, supertipo, columnas...</summary>
        public string Expected { get; set; }

        /// <summary>Tipo de dato que pide el plan para un atributo (null si no lo pide, p. ej. un atributo de referencia).</summary>
        public string ExpectedType { get; set; }

        /// <summary>Largo que pide el plan para un atributo (null si no lo pide).</summary>
        public int? ExpectedLength { get; set; }

        /// <summary>Texto corto para el usuario, en el idioma pedido.</summary>
        public string UserText { get; set; }
    }
}
