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
- **Manejo de errores**: GeneXus no tiene Try/Catch. En un Business Component, `Success()` o `Fail()` y `GetMessages()` después de cada operación

### Operadores y Expresiones

GeneXus soporta un rico conjunto de operadores para construir expresiones:

#### Operadores Aritméticos
- Suma (+), resta (-), multiplicación (*), división (/)
- Módulo (%), potencia (^)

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
- Funciones de agregación en contexto de bucles (Sum, Count, Max, Min, Average)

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
- **Triggers**: Código que se ejecuta en un momento del ciclo de vida de una Transaction. Las reglas que tienen momento se escriben en Rules con el sufijo `on <evento>` (ver `genexus-rules-rag.md`)
- **Events**: Definidos como bloques de Code asociados a nombres de evento específicos
- **Web Forms**: Construidos mediante la disposición de controles en un diseño visual

### Integración con el Entorno de Desarrollo
La sintaxis de GeneXus está diseñada para funcionar efectivamente con:
- **Autocompletado**: El IDE puede sugerir opciones válidas basado en el contexto sintáctico
- **Resaltado de sintaxis**: Diferentes colores y estilos para distintos tipos de elementos
- **Detección de errores en tiempo real**: Identificación de problemas sintácticos antes de compilar
- **Refactorización**: Transformaciones seguras del código que preservan el significado

Este conocimiento teórico proporciona la base necesaria para comprender y aplicar efectivamente las técnicas operativas detalladas en el skill correspondiente para trabajar con la sintaxis de GeneXus.

## Formas verificadas en la referencia oficial de GeneXus 18

Lo que está aquí sale de la referencia oficial. Lo que no aparece aquí no se da por válido.

### Control de flujo y ciclos
```geneexus
If &Edad >= 18
    msg(!"Adulto", status)
Else
    If &Edad >= 13
        msg(!"Adolescente", status)
    Else
        msg(!"Niño", status)
    EndIf
EndIf

Do Case
    Case &Estado = OrderStatusType.Pending
        msg(!"Pendiente", status)
    Case &Estado = OrderStatusType.Approved
        msg(!"Aprobado", status)
    Otherwise
        msg(!"Desconocido", status)
EndCase

Do While &Contador < 10
    &Contador += 1
EndDo

For &i = 1 To 10 Step 2
    &Suma += &i
EndFor

For &Item in &Coleccion
    &Total += &Item
EndFor
```
- `Exit` sale del ciclo actual (`For`, `For each`, `Do While`).
- `Return` sale del objeto. No lleva valores: los parámetros `out` se devuelven solos.
- `Commit` confirma la unidad de trabajo; `Rollback` la deshace. Según la referencia, `Rollback` se usa dentro de `For Each`.

### Funciones de texto
```geneexus
&n = Len(&texto)
&parte = SubStr(&texto, 2, 3)     // SubStr(!"GeneXus", 2, 3) = "ene" (base 1)
&pos = StrSearch(&texto, !"e")    // StrSearch(!"GeneXus", !"e") = 2 (base 1)
&t = Trim(&texto)                 // también LTrim, RTrim
&m = Upper(&texto)                // también Lower
&c = Concat(&a, &b, !" ")         // el separador es opcional
&s = Format(!"Total: %1", &Total)
&v = Val(&texto)                  // texto a numérico
&txt = Trim(Str(&numero))         // numérico a texto
```

### Funciones de fecha y hora
```geneexus
&Hoy = Today()
&Ahora = Now()
&f = #2025-07-11#                 // literal de fecha: #aaaa-mm-dd#
&f2 = &f + 5                      // suma días (AddDays() no existe)
&f3 = AddMth(&f, 2)               // suma meses
&f4 = AddYr(&f, 1)                // suma años
&anio = Year(&f)
&mes = Month(&f)
&dia = Day(&f)
&seg = TDiff(&fechaHora1, &fechaHora2)   // diferencia en segundos
```
`AddMonths`, `AddYears` y `DateDiff` no aparecen en la referencia.

### Condicional en línea y nulos
```geneexus
&Estado = Iif(&Edad >= 18, !"Adulto", !"Menor")
If &Campo.IsEmpty()
    msg(!"Falta dato", status)
EndIf
```

### Operadores de asignación
```geneexus
&Potencia = &Base ^ &Exponente
&Contador += 1
&Contador -= &Resta
&Precio = &Precio * 2             // *=, /= y ^= no son válidos
```

### Llamadas a Procedures
```geneexus
&Descuento = CalcularDescuento(&Monto)     // argumentos posicionales
CalcularDescuento.Call(&Monto, &Descuento)
Facturacion.CalcularDescuento.Call(&Monto, &Descuento)
```
`Call 'X'`, `receiving` y `returning` no son válidos.

### Serialización JSON de un SDT
```geneexus
&json = &dto.ToJson()
&ok = &dto.FromJson(&json)        // FromJson es método de la variable; devuelve Boolean
```

### Mensajes de salida
```geneexus
msg(Format(!"Total: %1", &Total), status)
```