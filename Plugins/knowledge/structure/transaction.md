# Transaction — Reglas estructurales minimas
SourceCode: NO SourcePart. La Transaction no tiene codigo fuente directo. El codigo de eventos esta en EventsPart, las reglas en RulesPart, las variables en VariablesPart. La estructura fisica de la tabla esta en TablePart (columnas) e IndexPart (indices).
PK con *Id obligatorio
Atributos prefijados con nombre de Transaction
Niveles: STRONG (separado) vs WEAK (anidado)
Secciones (→SDK Parts): #Events (→EventsPart), #Rules (→RulesPart), #Conditions, #Variables (→VariablesPart)
Estructura fisica: TablePart (columnas, PK, FK), IndexPart (indices)
Eventos: Start, After Trn, Exit
Business Component = True para BC
