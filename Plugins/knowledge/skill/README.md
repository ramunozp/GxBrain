## SDK e Infraestructura: Manual de Operaciones para GeneXus 18

### ## Introducción

Este manual proporciona una guía completa para interactuar con el SDK de GeneXus 18 mediante programación. Cubre desde la configuración inicial hasta la manipulación avanzada de objetos, reglas y persistencia, permitiendo la generación de código operativo para la Knowledge Base (KB).

### ## Requisitos Previos

*   **GeneXus 18 instalado:** Asegúrate de tener GeneXus 18 instalado en tu sistema.
*   **SDK de GeneXus configurado:** Las referencias necesarias para el SDK deben estar correctamente configuradas en tu entorno de desarrollo.
*   **Entorno de Desarrollo C#:** Se asume un entorno de desarrollo C# (Visual Studio, VS Code con .NET SDK).

### ## Inicialización del Contexto GeneXus

La correcta inicialización del contexto de GeneXus es **mandatoria** para interactuar con cualquier elemento de la KB (abrir, cerrar, manipular objetos). Utiliza el siguiente código al inicio de tu aplicación o servicio:

```csharp
// --- Manipulación Programática ---
// El contexto SDK de GeneXus se inicializa automáticamente al cargar el paquete.
// No es necesario llamar a ArtechContext.Initialize() — esta API no existe en build 18.15.13.

// Ejemplo de apertura de KB (una vez inicializado el contexto):
// KnowledgeBase kb = KnowledgeBase.Open("ruta/a/tu/KnowledgeBase.gxw");
// ... realizar operaciones ...
// kb.Close();
```

### ## Estructura del Skill

Este Skill se organiza en varios archivos Markdown, cada uno cubriendo un aspecto específico del SDK de GeneXus 18:

*   `README.md`: Introducción, configuración y punto de entrada.
*   `genexus-sintaxis.md`: Creación de objetos, variables, atributos y condiciones.
*   `genexus-triggers.md`: Orden de ejecución de Rules, Triggers y DB, con ejemplos.
*   `genexus-api.md`: Uso avanzado de anotaciones SDK (Descripciones, Métodos REST, Seguridad).
*   `genexus-bc.md`: Ciclo de vida de Business Components (CRUD, manejo de errores).
*   `genexus-attributes.md`: Definición y manipulación de atributos.
*   `genexus-best-practices.md`: Buenas prácticas generales.
*   `genexus-dataprovider.md`: Creación y manipulación de DataProviders.
*   `genexus-dataselector.md`: Creación y manipulación de DataSelectors.
*   `genexus-events.md`: Manejo de eventos y código en el 'Source' de objetos.
*   `genexus-procedures.md`: Creación y manipulación de Procedures.
*   `genexus-sdt.md`: Definición y manipulación de SDTs.
*   `genexus-transactions.md`: Creación y manipulación de Transactions.
*   `genexus-webcomponent.md`: Creación y manipulación de Web Components.
*   `genexus-formula.md`: Lógica de fórmulas de agregación y filtros.
*   `../structure/actions.md`: Vocabulario canónico de acciones y parámetros.
*   `../templates/README.md`: Documentación de templates de acciones.

### ## Consideraciones Generales

*   **Nomenclatura Genérica:** Se utiliza nomenclatura genérica como `Entity`, `Record`, `Attribute`, `Variable`, `Rule` para la consistencia en la generación de código.
*   **Densidad de Código:** Se mantiene un ratio aproximado de 80% código / 20% explicación para maximizar la utilidad práctica.