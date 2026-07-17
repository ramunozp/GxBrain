# ExternalObject — Reglas estructurales minimas
SourceCode: sin Parts (wrapper de libreria nativa)
Expone librerias externas/SDK via metodos, propiedades, eventos
Sintaxis: Method (retorno, parametros), Property (tipo, acceso), Event (parametros)
Ejemplo: Camera con TakePhoto(), FlashEnabled, OnPhotoTaken
Tipos compatibles: GeneXus nativos (Character, Numeric, Boolean, SDT)
Buenas practicas: tipos compatibles, documentar libreria origen, async para operaciones largas
Sin SourcePart, sin EventsPart, sin RulesPart, sin VariablesPart
