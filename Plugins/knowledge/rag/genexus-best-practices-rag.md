<!-- creado por RAMP -->
# Mejores Prácticas en GeneXus: Fundamentos Teóricos

## GeneXus NO es Basic, Pascal, C# ni ningún otro lenguaje (leer antes de escribir código)

El lenguaje de GeneXus (código en Procedure/Event/etc.) tiene su PROPIA sintaxis de control de flujo,
distinta de la de otros lenguajes — no asumir sintaxis de otro lenguaje "porque es parecido". Errores
reales reproducidos por escribir sintaxis de otro lenguaje:

- **`If`**: NUNCA lleva la palabra `then` (no es Basic/Pascal). `If <condición>` directo, cierra con `EndIf`.
  Mal: `If &x > 0 then`. Bien: `If &x > 0`.
- **`ElseIf` NO EXISTE en GeneXus** (error real reproducido dos veces: GeneXus 18 U14 lo rechaza con
  `Invalid attribute 'ElseIf'`, lo trata como un identificador desconocido). Para "else if" hay que
  anidar: `Else` seguido de un `If` propio, con su propio `EndIf` de cierre.
  Mal: `ElseIf &x > 1000`. Bien:
  ```
  If &x <= 0
      ...
  Else
      If &x <= 1000
          ...
      Else
          ...
      EndIf
  EndIf
  ```
- **`For Each ... EndFor`**: no es `For ... Next` (Basic) ni `for(...)` (C-like).
- **`Do While <cond> ... EndDo`**: no es `while(...) {}`.
- Asignación es `=` (no `:=` salvo casos SDT específicos documentados aparte, no `==` para comparar).
- Todo bloque que abre (`If`, `For Each`, `Do While`, `While`) cierra con su propia palabra `End*`
  correspondiente (`EndIf`, `EndFor`, `EndDo`, `EndWhile`) — nunca con `}` ni `end` genérico.

## Límites de longitud en la KB (Description y nombres) — leer antes de crear/editar objetos

Verificado contra `INFORMATION_SCHEMA.COLUMNS` de una KB real (SQL Server, build 18.15.13, 2026-07-17):

- **`description`** de CUALQUIER objeto, atributo, variable, item de SDT o método externo: **máximo 256 caracteres**.
  Columna real: `OBJECT.obj_title` (también `EntityVersion.EntityVersionDescription` / `ModelEntityVersion.ModelEntityVersionDescription`).
- **Nombre** (`objectName`, `attrName`): el límite NO es fijo — se calcula leyendo la preferencia del
  modelo (`SignificantTableNameLength` para Transaction/Table, `SignificantAttributeNameLength` para
  atributos, `SignificantObjectNameLength` para el resto de objetos), que el usuario puede cambiar en
  cualquier momento desde las propiedades del modelo en el IDE (default GeneXus: 30 caracteres). El
  techo físico absoluto es 128 caracteres (columna `OBJECT.obj_name`), pero casi siempre el límite
  real configurado es menor. Los tools de creación (`create_object`, `add_transaction_attribute`,
  `add_transaction_level`) leen esta preferencia EN VIVO en cada llamado y, si el nombre la supera,
  devuelven un error con el número exacto permitido — no truncan el nombre en silencio (a diferencia
  de `description`), porque acortar un identificador puede generar colisiones o nombres inválidos.

Si se supera el límite de `description`, GeneXus rechaza el `Save()` COMPLETO del objeto con:
`String or binary data would be truncated in table '...OBJECT', column 'obj_title'`

Este error NO indica qué campo ni qué línea de código falló — es un rechazo de SQL al insertar/actualizar,
no un error de sintaxis. Reintentar con otra descripción igual de larga repite el mismo error indefinidamente
(bug real reproducido: Transaction ViajeDespacho, 2026-07-17, 5 reintentos fallidos en ~10 minutos antes de
detectar la causa). **Escribir descripciones concisas, de máximo 256 caracteres, desde el primer intento.
Para nombres de objetos/atributos, usar identificadores cortos (30-40 caracteres) salvo que se confirme
que el modelo tiene configurado un límite mayor.**

## NUNCA llamar/referenciar un objeto sin confirmar que existe

Error real MÁS repetido después de sintaxis (`src0287: Program 'X' does not exist or is inaccessible`,
36 ocurrencias en el historial de esta KB): un `Call(NombrePrograma, ...)`, `Prompt(...)` o referencia a
otro objeto en el código generado apunta a un Procedure/WebPanel que **nunca se creó realmente** — casos
reales: `WPSeleccionClientes` (18 veces), `ConsultarSaldoCliente` (15), `AuditarFactura` (12). Pasa cuando
el plan describe un flujo completo ("seleccionar cliente y auditar la factura") pero solo termina creando
ALGUNOS de los objetos que ese flujo menciona — el código de un objeto YA CREADO queda llamando a otro
que quedó solo en la idea, nunca en un `create_object` real.

**El resumen del manifiesto de la KB (sección "Mapa de la KB" de este contexto) SOLO trae conteos por
tipo — NO lista nombres de objetos individuales.** No sirve para confirmar si `WPSeleccionClientes`
existe. Antes de escribir `Call(X, ...)`, `Prompt(X, ...)` o cualquier referencia a un objeto **que no
esté siendo creado en ESTE MISMO plan** (ni ya se leyó su contenido en "Contenido del objeto" de este
contexto), llamar `check_object_exists` para confirmarlo. Si no existe:
- Si el flujo lo necesita de verdad, **incluir su `create_object` en el mismo plan** (no asumir que ya
  existe o que "se crea solo").
- Si no es imprescindible para lo que pidió el usuario, omitir esa llamada en vez de referenciar un
  objeto fantasma.

## ¿Qué son las Mejores Prácticas?

Las mejores prácticas en GeneXus son diretrizes, principios y enfoques establecidos que han demostrado ser efectivos para desarrollar aplicaciones mantenibles, escalables y de alta calidad. Representan el conocimiento acumulado de la comunidad y la experiencia práctica en lugar de simples reglas arbitrarias.

## Filosofía detrás de las Mejores Prácticas

### Enfoque Basado en Principios vs Reglas Rígidas

Las mejores prácticas efectivas se basan en principios subyacentes más que en reglas inflexibles:
- **Principios**: Verdades fundamentales que guían la toma de decisiones (por ejemplo, "la cohesión alta y el acoplamiento bajo conducen a mejor mantenibilidad")
- **Reglas**: Aplicaciones específicas de principios en contextos particulares (por ejemplo, "limitar procedures a 5-7 parámetros")
- **Adaptabilidad**: La capacidad de aplicar principios de forma contextual según las circunstancias específicas

Este enfoque permite que los desarrolladores entiendan el *por qué* detrás de cada recomendación y adapten su aplicación según sea necesario.

### Evolución con la Tecnología

Las mejores prácticas no son estáticas; evolucionan junto con:
- Nuevas versiones de GeneXus y sus capacidades
- Cambios en los paradigmas de desarrollo de software
- Lecciones aprendidas de proyectos reales en la industria
- Avances en áreas como seguridad, rendimiento y experiencia de usuario

## Categorías de Mejores Prácticas GeneXus

### Arquitectura y Estructura de la Aplicación

#### Separación de Responsabilidades
Dividir la aplicación en capas con responsabilidades bien definidas:
- **Presentación**: Interfaz de usuario y manejo de interacción
- **Lógica de Negocio**: Reglas y procesos que definen el comportamiento de la aplicación
- **Acceso a Datos**: Interacción con sistemas de almacenamiento persistente
- **Integración**: Comunicación con sistemas externos y servicios

#### Arquitectura en Capas vs Arquitectura Monolítica
- **Ventajas de capas**: Mejor mantenibilidad, reutilización, testabilidad y escalabilidad
- **Consideraciones**: Sobrehead de comunicación entre capas, necesidad de mapeo entre capas

### Modelado de Datos y Persistencia

#### Diseño de Transacciones Efectivas
- **Cohesión semántica**: Agrupar atributos que pertenecen conceptualmente a la misma entidad
- **Normalización adecuada**: Balance entre eliminar redundancia y mantener rendimiento
- **Atributos redundantes estratégicos**: Duplicación controlada de datos para mejorar rendimiento de lectura
- **Índices estratégicos**: Creación cuidadosa de índices para soportar patrones de consulta comunes

#### Uso Adecuado de BCs vs Transacciones Directas
- **Cuándo usar BCs**: Lógica de backend, servicios REST, situaciones que requieren validaciones y triggers
- **Cuándo considerar transacciones directas**: Operaciones simples de CRUD en interfaces donde la lógica de negocio no es necesaria

### Diseño de Lógica de Negocio

#### Procedures bien estructurados
- **Responsabilidad única**: Cada procedure debería tener una razón clara para existir
- **Nivel de abstracción apropiado**: Ni demasiado bajo (detalles de implementación) ni demasiado alto (vago e inútil)
- **Longitud adecuada**: Lo suficientemente corto para ser comprendido de una vista, lo suficientemente largo para ser significativo

#### Manejo de Errores y Excepciones
- **Diferenciación clara**: Errores de validación (recuperables) vs errores del sistema (a menudo no recuperables)
- **Notificación apropiada**: Informar al usuario o al sistema según corresponda
- **Registro adecuado**: Información suficiente para diagnóstico sin exponer datos sensibles
- **Recuperación cuando es posible**: Estrategias para intentar operaciones alternativas o recuperarse de fallos temporales

### Interfaz de Usuario y Experiencia

#### Diseño de WebPanels Efectivos
- **Enfoque en la tarea**: Cada webpanel debería apoyar una tarea específica del usuario
- **Flujo lógico**: Orden natural de campos y acciones que sigue la forma en que los usuarios piensan
- **Feedback adecuado**: Respuestas claras a acciones del usuario (éxito, error, progreso)
- **Accesibilidad**: Diseño que considere usuarios con diferentes capacidades

#### Uso de WebComponents
- **Encapsulamiento adecuado**: Responsabilidad bien definida y acoplamiento suelto con el contenedor
- **Reutilización verdadera**: Diseñado genuinamente para ser usado en múltiples contextos
- **Interfaz clara**: Parámetros de entrada y eventos de salida bien documentados y consistentes

### Rendimiento y Escalabilidad

#### Consultas de Datos Eficientes
- **Aprovechamiento de índices**: Diseñar consultas que utilicen índices existentes
- **Evitar seleccionar en exceso**: Traer solo los datos que realmente se necesitan
- **Paginación adecuada**: Para listas grandes, traer resultados en páginas manejables
- **Cacheo estratégico**: Almacenar resultados costosos de cálculo cuando sea apropiado

#### Operaciones en Lote
- **Procesamiento eficiente**: Manejar grandes volúmenes de datos sin sobrecargar el sistema
- **Transacciones apropiadas**: Agrupar operaciones relacionadas cuando sea beneficioso para la integridad
- **Manejo de recursos**: Liberar recursos externos (conexiones de red, handles de archivo) de forma oportuna

### Seguridad y Privacidad

#### Protección de Datos Sensibles
- **Minimización**: Recopilar y almacenar solo los datos estrictamente necesarios
- **Cifrado adecuado**: En reposo y en tránsito para información sensible
- **Control de acceso**: Restricción basada en roles y principio de mínimo privilegio
- **Auditoría**: Registro de accesos y modificaciones a datos críticos

#### Validación y Saneamiento de Entrada
- **Defensa en profundidad**: Validación en múltiples capas (cliente, servicio, base de datos)
- **Lista blanca vs lista negra**: Preferir definir lo que está permitido sobre intentar bloquear lo prohibido
- **Codificación de salida**: Prevenir ataques de inyección mediante codificación apropiada según el contexto

## Funciones Numéricas Built-in Reales

GeneXus NO tiene funciones `Sqrt()`, `Power()`, `Floor()`, `Rand()` ni `ToString()`. Estos son los 5
nombres MÁS repetidos en errores reales de esta KB (`src0294: Unknown function`) — el modelo los asume
porque existen con ese nombre en C#/Java/Python/JS, pero GeneXus tiene sus propios nombres. NO inventar
nombres de otro lenguaje aunque parezcan lógicos — verificar acá o con la tool de conocimiento antes de
usar una función que no esté en esta lista.

- **Funciones numéricas que sí existen**: Abs, Round, Trunc, Mod, Max, Min.
- **Potencia/exponente**: operador `^` (acento circunflejo, NO `**` como en Python/JavaScript) —
  `&base ^ &exponente`. Verificado contra docs.genexus.com/en/wiki?6882,Category:Operators=
  (Operadores Aritméticos de GeneXus: `( )`, `^` potencia, `*`, `/`, `+`, `-`).
- **Raíz cuadrada**: usar `^` con exponente 0.5 — `&x ^ 0.5` (NO existe función Sqrt, y `**` NO es
  un operador válido en GeneXus — es un error común asumir la sintaxis de Python/JS).
- **Redondear hacia abajo (Floor)**: usar `Trunc(&valor)` (NO existe función Floor). Para negativos,
  Trunc trunca hacia cero, no hacia menos infinito — si eso importa, ajustar con una condición explícita.
- **Número aleatorio (Rand)**: la función real es `Random()` — SIN parámetros, devuelve Numeric(11.9)
  en el rango [0,1]. Ej: `&Numero = Random()`. Para un entero en un rango: `&Numero = Trunc(Random() * (&max - &min + 1)) + &min`.
  Verificado contra docs.genexus.com/en/wiki?8479,Random+function=. NO existe función `Rand()`.
- **Convertir numérico a texto (ToString)**: la función real es `Str(Value [, Length [, Decimals]])`,
  normalmente envuelta en `Trim()` para sacar el padding — `Trim(Str(&numero))` o
  `Trim(Str(&numero, 12, 2))` para controlar longitud/decimales. NO existe función/método `.ToString()`
  ni `ToString(&numero)`. Verificado contra docs.genexus.com/en/wiki?7474,Str+function=.
  Para el camino inverso (texto a numérico): `Val(&texto)`.

## Fundamentos Psicológicos y Sociotécnicos

### Carga Cognitiva y Legibilidad del Código
- **Principio de mínima sorpresa**: El código debería comportarse de la manera que un desarrollador razonablemente esperaría
- **Consistencia**: Estilos y patrones uniformes reducen la carga de aprendizaje y mantenimiento
- **Abstracción adecuada**: Ocultar complejidad innecesaria mientras expone lo necesario para la tarea actual
- **Nombre significativo**: Identificadores que comuniquen propósito plutôt que solo contenido

### Colaboración y Mantenibilidad
- **Código como comunicación**: El código principal se lee más veces de las que se escribe
- **Contexto compartido**: Prácticas que facilitan que múltiples desarrolladores trabajen efectivamente juntos
- **Reducción de fricción**: Eliminar obstáculos innecesarios al flujo de trabajo de desarrollo
- **Facilitar el aprendizaje**: Hacer que sea fácil para nuevos miembros del equipo comprender y contribuir

## Relación con Otros Conceptos GeneXus

### Conexión con la Filosofía de Bajo Código
GeneXus como plataforma de bajo código influye en cómo se aplican las mejores prácticas:
- **Abstracción apropiada**: Aprovechar las capacidades de la plataforma mientras se comprende qué está sucediendo debajo
- **Equilibrio entre automatización y control**: Saber cuándo dejar que GeneXus maneje detalles y cuándo intervenir explícitamente
- **Aprovechar lo generado**: Entender y trabajar con el código que GeneXus genera en lugar de luchar contra él

### Integración con el Ciclo de Vida de Desarrollo
Las mejores prácticas se aplican a lo largo de todo el ciclo de vida:
- **Análisis y diseño**: Modelado adecuado que considere tanto necesidades actuales como futuras
- **Implementación**: Codificación que siga principios de calidad y mantenibilidad
- **Prueba**: Estrategias que verifiquen tanto funcionalidad correcta como calidad del código
- **Despliegue y operación**: Consideraciones de monitoreo, mantenimiento y evolución continua

## Evolución y Adaptación

### Evaluación Continua de Prácticas
Las mejores prácticas no deben seguirsi ciegamente; requieren evaluación regular:
- **Retrospectivas**: Revisar qué funcionó y qué no en proyectos completados
- **Métricas objetivas**: Utilizar indicadores cuantificables cuando sea posible (defectos por línea de código, tiempo de despliegue, etc.)
- **Adaptación contextual**: Modificar prácticas según el tamaño del equipo, experiencia del dominio, críticas del proyecto, etc.

### Aprendizaje Organizacional
Convertir experiencias individuales en conocimiento compartido:
- **Documentación de lecciones aprendidas**: Registrar tanto éxitos como fracasos con análisis de causas raíz
- **Compartir conocimiento**: Mecanismos para difundir lo aprendido a todo el equipo o organización
- **Estándares evolutivos**: Actualizar guías y plantillas basado en nueva evidencia y experiencia

Este conocimiento teórico proporciona la base necesaria para comprender y aplicar efectivamente las técnicas operativas detalladas en el skill correspondiente para implementar mejores prácticas en GeneXus.