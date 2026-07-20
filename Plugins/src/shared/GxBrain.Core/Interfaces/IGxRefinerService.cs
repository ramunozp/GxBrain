using System;
using System.Threading;
using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    public interface IGxRefinerService
    {
        // onProgress: callback best-effort para que el llamador (panel) muestre un indicador en vivo
        // mientras el corrector hace sus ciclos — sin esto, una corrección de varios minutos no muestra
        // ningún cambio en la UI hasta que termina o se cuelga. Null-safe: quien no lo necesite, no lo pasa.
        //
        // knownFailedDryRun: el llamador (GxBrainCoordinator.ValidateAndCorrect) YA corrió ValidateStrong
        // una vez sobre estas mismas 'actions' antes de decidir llamar a Refine (así sabe si hace falta
        // corregir). Sin este parámetro, el ciclo 1 de Refine repetía esa MISMA validación completa desde
        // cero — recrear el objeto temporal, clonar todos los atributos/niveles/rules/events del objeto
        // real, aplicar el plan de nuevo — con el resultado garantizado idéntico (mismas actions, mismo
        // estado de la KB real, medio segundo después). Pasar el resultado ya conocido evita esa segunda
        // pasada completa, que en un Transaction con varios atributos cuesta ~20s reales por sí sola.
        // kbLimitsHint: bloque de texto con los límites REALES de la KB activa (descripción, nombres de
        // atributo/variable/objeto/tabla) — pedido explícito del usuario: evitar errores desde el inicio
        // en vez de solo reaccionar después de que GeneXus ya rechazó. Se antepone al prompt de
        // corrección para que el modelo no repita el mismo error de longitud al reescribir. Null-safe.
        RefinerResult Refine(SessionContext session, string llmResponse, string objectType, string model = null,
            Action<string> onProgress = null, DryRunResult knownFailedDryRun = null, string kbLimitsHint = null,
            CancellationToken cancellationToken = default(CancellationToken));
    }
}
