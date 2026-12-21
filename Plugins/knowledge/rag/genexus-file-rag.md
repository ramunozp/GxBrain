<!-- creado por RAMP -->
# File RAG — GeneXus

## Definición
El objeto `File` almacena un recurso externo dentro de la KB (JSON, XML, TXT, INI, scripts, etc.) para intercambio de información o empaquetado en el despliegue.

## Reglas
- El nombre incluye la extensión en minúsculas (p. ej. `AppSettings.json`).
- Texto en UTF-8: `.txt`, `.json`, `.xml`, `.ini`, `.bat`, `.sh`, `.cs`, `.java`… Los binarios (`.mp3`, `.ttf`, `.dll`, `.exe`…) son de solo lectura: nunca generar contenido binario.
- Evitar tabuladores/espacios al inicio o final salvo que el formato los requiera.
- Los `File` van solo bajo módulos (no bajo folders).
- No guardar secretos reales (claves, tokens) en el contenido.

## Fuente
Nexa `object-file.md`. La lista "extensiones válidas" y "MimeType" de versiones anteriores no tenía fuente y se eliminó.
