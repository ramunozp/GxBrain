# URLRewrite — Reglas estructurales minimas
SourceCode: RulesPart (Pattern, Replacement)
Mapea URLs amigables a objetos web GeneXus via reglas regex
Sintaxis: Rewriter Name, Rule { Pattern = "/route/(\d+)/", Replacement = "Object.aspx?id=$1" }
Grupos de captura: $1, $2, etc. para referenciar matches del regex
Buenas practicas: validar regex, documentar resultados, usar grupos de captura, probar antes de deploy, evitar reglas conflictivas
Sin SourcePart, sin EventsPart, sin VariablesPart, sin WebFormPart
