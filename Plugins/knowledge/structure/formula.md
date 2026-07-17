# Formula — Reglas estructurales minimas
SourceCode: aplica en Transaction (RulesPart) o como objeto Global
Define formulas de agregacion y calculos sobre atributos de la base de datos
Tipos: Global (aplica a toda la tabla), de Transaction (dentro del contexto Trn)
Funciones: Sum(), Count(), Max(), Min(), Avg(), Find(), Udp()
Where: condicion de filtro sobre la formula
Atributos: deben existir en la tabla extendida de la Transaction
Optimizacion: usar atributos indexados en Where para performance
Sin Parts propios — es una funcionalidad de Transaction o un objeto Global Formula
