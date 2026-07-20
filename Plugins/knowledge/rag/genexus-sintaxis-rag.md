<!-- creado por RAMP -->
# Sintaxis y Palabras Clave de GeneXus: Fundamentos Teóricos

## ¿Qué es la Sintaxis en GeneXus?

La sintaxis en GeneXus constituye el conjunto formal de reglas que definen cómo se deben escribir los elementos válidos del lenguaje. No es simplemente una cuestión de "escribir correctamente", sino el marco estructural que permite que el compilador e interprete de GeneXus comprenda, procese y genere código a partir de lo que el desarrollador escribe.

## Naturaleza de un Lenguaje de Programación de Bajo Código

GeneXus, como plataforma de bajo código, presenta características únicas en su sintaxis:

### Abstracción y Concreción
- **Nivel de abstracción adecuado**: La sintaxis permite expresar conceptos de negocio sin perder precisión técnica
- **Equilibrio entre declarativo e imperativo**: Combina la especificidad de lo que se quiere lograr con la flexibilidad de cómo lograrlo cuando es necesario
- **Capas de abstracción**: Desde lo muy abstracto (definiciones de objetos de negocio) hasta lo concreto (specificaciones de UI y detalles de implementación)

### Integración de Paradigmas
GeneXus integra varios paradigmas de programación en su sintaxis:
- **Declarativo**: Para definir qué se quiere (estructuras de datos, relaciones, reglas de negocio)
- **Imperativo**: Para especificar cómo hacer algo cuando el enfoque declarativo no es suficiente
- **Orientado a objetos**: En la modelado de entidades y sus relaciones
- **Basado en reglas**: Para lógica de validación y derivación automática

## Componentes de la Sintaxis GeneXus

### Estructura de Declaraciones

La sintaxis de GeneXus se organiza alrededor de varios tipos de declaraciones fundamentales:

#### Declaraciones de Estructura
Definen la "forma" de los datos y objetos:
- **Transaction**: Define entidades persistentes con CRUD automático
- **Procedure**: Encapsula lógica de negocio reutilizable
- **WebPanel**: Define interfaces de usuario web
- **WebComponent**: Crea componentes UI reutilizables
- **SDT**: Estructura tipos de datos complejos para transferencia
- **DataProvider**: Define consultas de datos declarativas

#### Declaraciones de Comportamiento
Especifican qué hacen los objetos:
- **Rules**: Lógica de validación y derivación automática
- **Triggers**: Código que se ejecuta en puntos específicos del ciclo de vida
- **Events**: Respuestas a acciones del usuario o del sistema
- **Code**: Secuencias imperativas de instrucciones

### Elementos de los Declaraciones

Cada tipo de declaración contiene elementos específicos que siguen reglas sintácticas particulares:

#### Atributos y Variables
- **Definición de tipos**: Especificar el tipo de dato (Character, Numeric, Date, Boolean, Blob, etc.)
- **Longitud y precisión**: Para tipos que lo requieren (Character length, Numeric decimals)
- **Valores por defecto**: Inicialización automática
- **Dominios y valores válidos**: Restricciones de valores permitidos
- **Fórmulas y expresiones**: Valores derivados de otros atributos o variables

#### Estructuras de Control
- **Condicionales**: If, Else, EndIf. `ElseIf` NO EXISTE (error real reproducido: `Invalid attribute 'ElseIf'`) — para "else if" anidar `Else` + `If` propio, cada uno con su propio `EndIf`.
- **Ciclos**: For each, For in, Do while, Endfor
- **Selección múltiple**: Do Case, Endcase
- **Manejo de excepciones**: Try, Catch, Endtry

### Operadores y Expresiones

GeneXus soporta un rico conjunto de operadores para construir expresiones:

#### Operadores Aritméticos
- Suma (+), resta (-), multiplicación (*), división (/)
- Módulo (%), potencia (**)

#### Operadores de Comparación
- Igualdad (=, <>), menor que (<), mayor que (>)
- Menor o igual (<=), mayor o igual (>=)

#### Operadores Lógicos
- Conjunción (AND), disyunción (OR), negación (NOT)

#### Operadores de Cadenas
- Concatenación (+), longitud (Length), substring (Substring)
- Conversión de caso (Upper, Lower), eliminación de espacios (LTrim, RTrim, Trim)

#### Funciones Especiales
- Fecha y hora (Today, Now, Year, Month, Day, etc.)
- Conversión de tipos (ToNumeric, ToCharacter, ToDate, etc.)
- Manejo de nulos (IsEmpty, IsNull)
- Funciones de agregación en contexto de bucles (Sum, Count, Max, Min, Find, Avg)

## Flujo de Procesamiento en GeneXus

Entender la sintaxis requiere comprender cómo GeneXus procesa lo que se escribe:

### Fase de Análisis
1. **Análisis léxico**: Divide el texto fuente en tokens (palabras clave, identificadores, operadores, literales)
2. **Análisis sintáctico**: Verifica que la secuencia de tokens siga las reglas gramaticales del lenguaje
3. **Análisis semántico**: Verifica que los elementos tengan sentido en su contexto (tipos correctos, variables declaradas, etc.)

### Fase de Generación
1. **Generación de código intermedio**: Representación interna independiente del lenguaje objetivo
2. **Optimización**: Mejoras en el código intermedio para rendimiento y tamaño
3. **Generación de código objetivo**: Producción del código final en el lenguaje seleccionado (Java, .NET, etc.)

## Relación entre Sintaxis y Semántica

Es crucial distinguir entre:
- **Sintaxis**: La forma correcta de escribir algo (¿es válido según las reglas del lenguaje?)
- **Semántica**: El significado de lo que se escribe (¿qué hace esto cuando se ejecuta?)

Una construcción puede ser sintácticamente correcta pero semánticamente incorrecta (por ejemplo, usar una variable antes de declararla en ciertos contextos, o intentar realizar una operación que no tiene sentido para los tipos de datos involucrados).

## Evolución de la Sintaxis

La sintaxis de GeneXus ha evolucionado para:
- Aprovechar nuevas capacidades de los plataformas objetivo
- Incorporar características de lenguajes de programación modernos
- Mejorar la legibilidad y reducirse el código necesario para tareas comunes
- Mejorar la integración con estándares web y servicios
- Aumentar la seguridad y reducir vulnerabilidades comunes

## Relación con Otros Conceptos GeneXus

La sintaxis sirve como medio para expresar todos los demás conceptos de GeneXus:

### Expresión de Estructuras de Datos
- **Transactions**: Definidas mediante bloques de atributos, índices, reglas y triggers
- **SDTs**: Definidas mediante bloques de propiedades y elementos
- **Procedures**: Definidos mediante parámetros, secciones privadas y bloques de código

### Especificación de Comportamiento
- **Rules**: Escritas usando condiciones y asignaciones dentro de bloques de Rule
- **Triggers**: Implementados como bloques de Code dentro de declaraciones de Trigger
- **Events**: Definidos como bloques de Code asociados a nombres de evento específicos
- **Web Forms**: Construidos mediante la disposición de controles en un diseño visual

### Integración con el Entorno de Desarrollo
La sintaxis de GeneXus está diseñada para funcionar efectivamente con:
- **Autocompletado**: El IDE puede sugerir opciones válidas basado en el contexto sintáctico
- **Resaltado de sintaxis**: Diferentes colores y estilos para distintos tipos de elementos
- **Detección de errores en tiempo real**: Identificación de problemas sintácticos antes de compilar
- **Refactorización**: Transformaciones seguras del código que preservan el significado

Este conocimiento teórico proporciona la base necesaria para comprender y aplicar efectivamente las técnicas operativas detalladas en el skill correspondiente para trabajar con la sintaxis de GeneXus.