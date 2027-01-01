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
Sin fuente oficial: una regla de categoría obligatoria y la prohibición de repetir un objeto en varios DPU. Solo consta que no debe haber duplicados dentro de un mismo DPU.

## Fuente
Fuente: documentación oficial de GeneXus.
