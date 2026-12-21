<!-- creado por RAMP -->
# DeploymentUnit RAG — GeneXus

## Definición
Un `Deployment Unit` (DPU) agrupa objetos que se despliegan juntos; normalmente se separa por capas (front office, backend, servicios). Desplegarlo empaqueta los objetos listados y sus dependencias según el comportamiento de despliegue de GeneXus.

## Reglas
- Una referencia a objeto por línea, calificando con el módulo cuando corresponda (`MyCompany.Salaries.CalculateSalaries`).
- Solo referencias admitidas por el objeto: objetos principales, objetos `File` y diagramas de proceso de negocio.
- No duplicar referencias dentro del mismo DPU; al actualizar, conservar las entradas existentes.
- El entorno puede referenciarlo por nombre en su región de Deployment Units.

## Nota
Las reglas "categoría definida" y "sin duplicación entre varios DPU" de versiones anteriores no tenían fuente; solo se verificó la ausencia de duplicados dentro de un mismo DPU.

## Fuente
Nexa `object-deployment-unit.md`.
