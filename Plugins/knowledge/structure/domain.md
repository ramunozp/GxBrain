# Domain — Reglas estructurales minimas
SourceCode: sin Parts (definicion de tipo de dato semantico)
Define un tipo de dato semantico reutilizable en atributos, variables y SDTs
Basado en: tipo nativo GeneXus (Character, VarChar, Numeric, Date, Boolean, etc.)
Propiedades: Name, Description, BaseType, Length, Decimals, EnumValues, FixedValues
Enumerados: lista de valores fijos (EnumValues = {"Valor1", "Valor2"})
Uso: en Attribute.Type, Variable.Type, SDT miembro.Type
Creacion: via CREATE_OBJECT con type="Domain"
Sin Parts propios — no tiene codigo fuente, solo definicion de tipo
