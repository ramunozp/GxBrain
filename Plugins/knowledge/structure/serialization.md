# Serialization — Reglas estructurales de SDT/BC
SourceCode: aplica a SDT y BC, no es un objeto independiente
Permite convertir objetos GeneXus (SDT, BC) a JSON y viceversa
Metodos: ToJson() (objeto a string JSON), FromJson() (string JSON a objeto)
Aplica a: SDT, BC, Variables, Colecciones
Nombres de campos: por defecto usa el nombre del miembro del SDT. Puede personalizarse con JsonProperty.
Sin Parts propios — es una funcionalidad de SDT y BC
