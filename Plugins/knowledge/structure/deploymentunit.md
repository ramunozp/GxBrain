# DeploymentUnit — Reglas estructurales minimas
SourceCode: sin Parts (configuracion de despliegue)
Agrupa objetos para despliegue como categoria (frontend, backend, servicios)
Sintaxis: DeploymentUnit Name, Category = "backend"
Categorias: backend (servicios), frontend (UI), batch (procesos)
Asignacion: un objeto pertenece a un solo DeploymentUnit
Buenas practicas: categoria definida, objetos asignados existen en KB, un objeto por DPU
Sin SourcePart, sin EventsPart, sin RulesPart, sin VariablesPart
