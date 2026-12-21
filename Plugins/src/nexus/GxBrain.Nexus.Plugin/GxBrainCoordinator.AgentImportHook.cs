using System;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin
{
    // ══════════════════════════════════════════════════════════════════════════════
    // ENGANCHE DE IMPORT PARA LOS AGENTES AUTÓNOMOS — BLOQUEADO. Verificado con ildasm
    // (2026-07-23) contra los binarios reales del SDK. Resumen:
    //
    // El spec del Architect (03_arquitecto_specs.json) proponía suscribirse
    // programáticamente al topic `Artech.Architecture.Common.Events.ArchitectureEvents
    // .AfterKBObjectImport` ("event://KnowledgeBase/AfterKBObjectImport") del bus
    // Microsoft.Practices.CompositeUI.EventBroker, obteniendo el WorkItem raíz de la
    // aplicación para acceder a `workItem.EventTopics[topic].AddSubscription(...)`.
    //
    // Verificado con ildasm (build 18.14.5, `Artech.Architecture.Common.dll`, tanto la
    // referencia del feed NuGet `artech.architecture.common.sdk` como la física de
    // `C:\GeneXus\18\` — esta última protegida/ofuscada, no desensamblable en su
    // implementación, pero la METADATA pública —firmas, modificadores de visibilidad,
    // atributos con las constantes de topic— es la misma en ambas):
    //
    //   1. El topic SÍ existe: `ArchitectureEvents.AfterKBObjectImport` es un campo
    //      público `literal string` con valor "event://KnowledgeBase/AfterKBObjectImport"
    //      (confirma lo que el researcher ya había encontrado por búsqueda de cadenas).
    //   2. `Microsoft.Practices.CompositeUI.WorkItem` (la clase dueña de la propiedad
    //      `EventTopics`) está declarada `.class PRIVATE` en `Artech.Architecture.Common
    //      .dll` — es decir, NO es un tipo público. Un ensamblado externo (GxBrain) no
    //      puede ni siquiera nombrar ese tipo, mucho menos declarar un campo de ese tipo,
    //      llamar a `.EventTopics` sobre una instancia, ni invocar
    //      `EventTopic.AddSubscription`.
    //   3. No existe ningún miembro público, en ningún tipo al que GxBrain tenga acceso
    //      (`IGxServiceProvider`, `AbstractPackage`, `AbstractPackageUI`, `Services`,
    //      `UIServices`), que devuelva un `WorkItem` o su diccionario `EventTopics`.
    //      `IGxServiceProvider.GetService<TService>()` solo puede resolver tipos que
    //      implementen `IGxService` — `WorkItem` no lo implementa (ni podría, al ser
    //      privado). Se revisaron todos los candidatos que el spec pedía verificar
    //      (`obtencion_del_workitem.candidatos_a_verificar_por_backend`): ninguno expone
    //      el WorkItem ni el EventTopics.
    //
    // CONCLUSIÓN: la vía programática que el spec diseñó (obtener el WorkItem raíz y
    // suscribirse a `AfterKBObjectImport` vía `EventTopics[...].AddSubscription`) NO es
    // alcanzable desde un plugin de terceros en esta build — no es un problema de no
    // encontrar la firma exacta, es que el tipo contenedor (`WorkItem`) no es público.
    // Esto es un BLOQUEANTE REAL, tal como el spec anticipaba ("si no se encuentra, es
    // bloqueante, no adivinar, escalar al coordinador"). NO se implementó ninguna
    // suscripción al EventBroker.
    //
    // HALLAZGO ADICIONAL (no pedido explícitamente por el spec, encontrado en el mismo
    // barrido de ildasm, documentado para que el coordinador/usuario decida el próximo
    // paso — NO es una vía confirmada, es una pista con el mismo nivel de certeza que
    // el researcher ya usó para otras pistas de esta misma investigación):
    //
    //   `Artech.Architecture.Common.Packages.AbstractPackage` (clase base, vía
    //   `AbstractPackageUI`, de `GxBrainPackage`) IMPLEMENTA la interfaz PÚBLICA
    //   `Artech.Architecture.Common.Services.ISupportKnowledgeManager`, que declara
    //   (todos `public virtual`, ya heredados por GxBrainPackage sin ningún casting ni
    //   reflexión):
    //     - `void OnStartImporting()`
    //     - `void StartImportObject(KBObject kbObject)`
    //     - `void ReadPart(KBObjectPart part, XPathNavigator, ImportOptions, IReferenceResolver, OutputMessages)`
    //     - `void OnKBObjectReady(KBObject kbObject, IReferenceResolver, OutputMessages)`
    //     - `void OnKBObjectFinish(KBObject kbObject)`   ← candidato directo, recibe el KBObject ya resuelto
    //     - `void OnFinishImporting()`
    //   `AbstractPackage` implementa cada uno con un cuerpo `throw` (stub de ensamblado
    //   de referencia) — están pensados para que un package los SOBRESCRIBA.
    //
    //   Esto NO requiere WorkItem, NO requiere EventBroker, NO requiere reflexión: es
    //   un override de método virtual normal en `GxBrainPackage`, ya alcanzable hoy.
    //
    //   LO QUE NO SE PUDO VERIFICAR (por eso tampoco se implementó esto): el binario
    //   real de `Artech.Architecture.Common.dll` en `C:\GeneXus\18\` está protegido/
    //   ofuscado — ildasm no pudo desensamblar su implementación (mensaje: "Módulo
    //   protegido: no se puede desensamblar"), y el ensamblado de referencia del SDK
    //   NuGet tiene los cuerpos de método vacíos (stubs `throw`, propios de un
    //   ensamblado de solo-metadata para compilar). Por lo tanto NO se pudo confirmar
    //   con certeza si el motor de import de GeneXus invoca `OnKBObjectFinish` sobre
    //   TODOS los packages registrados para CUALQUIER objeto importado (lo que
    //   necesitaríamos), o solo sobre el/los package(s) que declaran ser dueños
    //   (`IObjectTypeProvider`) del TIPO de objeto en cuestión (GxBrain no declara ser
    //   dueño de ningún tipo de objeto KB — Transaction, WebPanel, etc. pertenecen al
    //   package base de GeneXus). Si fuera lo segundo, este hook nunca dispararía para
    //   los tipos de objeto que a GxBrain le interesan, y sería un camino muerto.
    //   No hay documentación pública de GeneXus Wiki citada ni verificada en esta
    //   corrida sobre el comportamiento exacto de `ISupportKnowledgeManager` — no se
    //   afirma como solución, se entrega como pista para que el coordinador decida si
    //   amerita una siguiente iteración (con acceso a documentación del SDK de
    //   extensiones de GeneXus, o una prueba empírica en el IDE real con logging).
    //
    // DECISIÓN TOMADA EN ESTA CORRIDA: no forzar ninguna de las dos vías por reflexión
    // a ciegas. Este archivo queda como el punto de enganche futuro (mismo patrón que
    // usa el motor para AfterOpenDocument/BeforeSaveDocument/AfterSaveDocument:
    // Init.../Dispose... llamados desde InitAgentEngine/DisposeAgentEngine), pero sus
    // dos métodos son no-op defensivos por ahora — no se dan de alta ninguna
    // suscripción ni override real. TriggerAgents (el chokepoint reutilizado, en
    // GxBrainCoordinator.Agents.cs) ya tiene la guarda de dedup simétrica por
    // (objKey, trigger) lista para cuando este hook se habilite.
    // ══════════════════════════════════════════════════════════════════════════════
    public partial class GxBrainCoordinator
    {
        // No-op defensivo: no hay ninguna suscripción que dar de alta todavía (ver
        // comentario de cabecera). Se deja como punto de enganche único para que,
        // cuando el coordinador/usuario decida el próximo paso (documentación externa
        // del SDK o prueba empírica en el IDE), la implementación real entre aquí sin
        // tener que tocar GxBrainCoordinator.Agents.cs de nuevo.
        private void InitAgentImportHook()
        {
            Log.Info("[GxBrain] InitAgentImportHook: enganche de import DESHABILITADO — " +
                "bloqueante sin resolver (WorkItem/EventTopics de CompositeUI no son accesibles " +
                "desde un plugin de terceros en esta build; ver cabecera de " +
                "GxBrainCoordinator.AgentImportHook.cs). Los triggers on_open/on_modify(manual)/" +
                "on_create+on_modify(plan de GxBrain) siguen funcionando sin cambios.");
        }

        private void DisposeAgentImportHook()
        {
            // Nada que desuscribir — InitAgentImportHook no da de alta nada todavía.
        }
    }
}
