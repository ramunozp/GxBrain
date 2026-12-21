<!-- creado por RAMP -->
# Sintaxis D2 (d2lang): reglas verificadas contra el compilador real

> Fuente: documentación oficial de D2 (d2lang.com) + verificación directa contra el binario
> `d2.exe` (knowledge/d2-validator/), 2026-07-15. A diferencia del RAG de Mermaid (que documenta
> bugs YA encontrados en producción), este es el punto de partida — todavía no hay historial de
> errores reales del LLM con D2, así que estas reglas son las verificadas como válidas, no una
> lista de "no hagas esto".

## Regla de oro

D2 usa UN SOLO lenguaje (nodo → arista, con anidamiento por llaves) para TODO tipo de diagrama —
a diferencia de Mermaid, no hay una sintaxis distinta por cada tipo. Lo que cambia es el `shape`
que se le asigna a un contenedor.

## Conexiones básicas

```d2
A -> B
A -> B: etiqueta del mensaje
A <-> B: bidireccional
A -- B: sin flecha
```

## Contenedores (anidamiento)

```d2
frontend: {
  Home: { }
  Attractions: { }
}
Home -> Attractions: navega
```

Los hijos van entre llaves `{ }` — NO se usa `subgraph` como en Mermaid.

## Clases de estilo reutilizables (equivalente a classDef/class de Mermaid)

```d2
classes: {
  ui: {
    style.fill: "#ffe6cc"
    style.stroke: "#ff6d00"
  }
  datos: {
    style.fill: "#cfe8ff"
    style.stroke: "#1c64f2"
  }
}

Home: {
  class: ui
}
```

Una sola clase: `class: nombreClase`. Varias clases: `class: [clase1, clase2]` (se aplican de
izquierda a derecha). Se define UNA vez el bloque `classes: { ... }` al principio del diagrama,
igual que `classDef` en Mermaid — pero aquí el nombre de la clave (`class`) es SIEMPRE igual, sin
importar el tipo de shape que tenga adentro.

## Tablas ER (equivalente a erDiagram de Mermaid)

```d2
users: {
  shape: sql_table
  id: int {constraint: primary_key}
  name: string
}
orders: {
  shape: sql_table
  id: int {constraint: primary_key}
  user_id: int {constraint: foreign_key}
}
orders.user_id -> users.id
```

Constraints reconocidos (se abrevian solos en el render): `primary_key` → PK, `foreign_key` →
FK, `unique` → UNQ. La relación entre tablas se conecta con la notación `tabla.columna`, no con
el nombre de la tabla sola.

## Clases UML (equivalente a classDiagram de Mermaid)

```d2
Customer: {
  shape: class
  +Id: int
  +Name: string
  -privateField: string
  +Save(): bool
}
```

Prefijos de visibilidad: `+` público, `-` privado, `#` protegido (sin prefijo = público). Un
campo con `(` en la clave es un MÉTODO (el valor es el tipo de retorno); sin `(` es un campo (el
valor es su tipo).

## Diagramas de secuencia (equivalente a sequenceDiagram de Mermaid)

```d2
flujo: {
  shape: sequence_diagram
  Usuario
  Sistema
  Usuario -> Sistema: Login
  Sistema -> Usuario: OK
}
```

Los actores se declaran implícitamente al nombrarlos (no hace falta `participant`/`actor` como
en Mermaid) — pero conviene declararlos ANTES de la primera conexión para fijar el orden en que
aparecen. El orden en que se escriben las conexiones es el orden real de la secuencia.

## Varios pares clave:valor en una misma línea

Si se ponen dos o más `clave: valor` en la MISMA línea dentro de un mapa `{ }`, hay que separarlos
con `;` — SIN el `;` el parser tira `unexpected text after (un)quoted string`:

```d2
ui: { style.fill: "#ffe6cc"; style.stroke: "#ff6d00" }
```

(Verificado: `{ style.fill: "#ffe6cc" style.stroke: "#ff6d00" }` sin `;` NO compila.)

## Valores con corchetes, espacios u otros caracteres especiales

El VALOR de una clave (no la clave en sí) debe ir entre comillas dobles si contiene `[`, `]` u
otros caracteres fuera de una palabra simple — sin comillas rompe con `unexpected text after
unquoted string`:

```d2
+CustomerId: "Numeric [PK]"
```

(Verificado: `+CustomerId: Numeric [PK]` sin comillas NO compila.)

## Saltos de línea y texto con caracteres especiales dentro de una etiqueta

Usar comillas dobles para texto con espacios/símbolos: `A: { label: "Texto con : dos puntos" }`
o directamente como etiqueta de conexión: `A -> B: "Texto: con caracteres especiales"`. Para
salto de línea dentro de una etiqueta, usar `\n` literal (SÍ es un salto real en D2, a diferencia
de Mermaid donde había que usar `<br/>` — no confundir las dos reglas).

## Alcance de este documento

Referencia de conocimiento general (RAG) para el pipeline de generación de reportes de KB
(`DocumentationPipeline.cs`, constante `D2Rules`) y para cualquier otra conversación donde se le
pida a GxBrain generar o revisar un diagrama D2 a mano. A medida que aparezcan errores reales del
LLM en producción (como pasó con Mermaid), documentarlos aquí con el patrón real encontrado.
