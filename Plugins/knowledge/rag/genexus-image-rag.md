<!-- creado por RAMP -->
# Image RAG — GeneXus

## Definición
Un objeto `Image` (IMG) es un contenedor de **variantes** de una misma imagen lógica; GeneXus elige la variante según el contexto.

## Variantes (entradas)
Cada entrada referencia un archivo físico (solo nombre de archivo, sin ruta) y puede llevar propiedades como `Description`, `Density`, `Language`, `RenderingMode` y `FlipsForRightToLeft`.
- Selección por **densidad** (si no hay exacta se escala la más cercana), por **idioma** (si no, el idioma base) y por **estilo** (si no, el estilo base).
- Cada entrada debe tener una combinación de propiedades única.

## Formatos
- Todas las plataformas: `.png`, `.jpeg`, `.bmp`, `.gif`.
- Solo web: `.svg`. No definir variantes de densidad ni de estilo para SVG (es independiente de resolución).

## Archivos
Los archivos físicos van en una carpeta con el nombre de la imagen junto a su definición (p. ej. `Logo\Logo@1x.png`, `Logo\Logo@2x.png`).

## Fuente
Documentación oficial de GeneXus (objeto Image).
