# Attribute — Reglas estructurales minimas
SourceCode: sin Parts (definicion de atributo en la KB)
Unidad minima de datos en GeneXus. Se define globalmente y se usa en Transactions.
Propiedades: Name, Description, Type (Character, VarChar, Numeric, Date, DateTime, Boolean, LongVarChar, Image, GUID), Length, Decimals, Nullable, Formula, EnumValues
Nombrado: PascalCase, sin prefijos especiales
Creacion: via ADD_ATTRIBUTE en Transaction, o directamente en la KB
Relaciones: Foreign Key via Reference TransactionName.AttributeName, SubType via SubTypeGroup
Sin Parts propios — se define como objeto KB, no tiene codigo fuente
