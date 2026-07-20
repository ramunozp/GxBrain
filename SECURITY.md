# Política de seguridad

## Versiones soportadas

GxBrain no publica versiones etiquetadas ni mantiene ramas de soporte a largo plazo: solo se da soporte de seguridad sobre el código de la rama `main`.

| Versión | Soportada |
| ------- | --------- |
| `main`  | ✅ |
| Cualquier fork o copia local desactualizada | ❌ |

## Reportar una vulnerabilidad

Si encontrás una vulnerabilidad de seguridad en este repositorio, **no abras un issue público**. Reportala de forma privada usando [GitHub Security Advisories](https://github.com/ramunozp/GxBrain/security/advisories/new) ("Report a vulnerability" en la pestaña **Security** del repositorio).

Incluí, en la medida de lo posible:

- Una descripción clara del problema y su impacto potencial.
- Pasos para reproducirlo (versión del plugin/build, entorno GeneXus, KB de prueba si aplica).
- Cualquier prueba de concepto o log relevante (sin datos sensibles de una KB real).

Vas a recibir una confirmación de recepción a la brevedad. El tiempo de resolución depende de la severidad y complejidad del hallazgo; se coordinará por el mismo canal privado del advisory.

## Alcance

GxBrain es un plugin DLL para GeneXus 18 que conecta el IDE con un LLM vía el protocolo MCP. Son de interés especial los reportes relacionados con:

- Bypass del filtro de entrada (`GxBrainLaws`) o de las reglas no configurables por el usuario.
- Ejecución de escritura sobre la KB sin pasar por el flujo de validación/aprobación (DryRun, Sentinel, diff).
- Fugas de credenciales, cadenas de conexión, o contenido interno de prompts/reglas del sistema.
- Vulnerabilidades en el servidor MCP (`McpHttpServer`) expuesto localmente (puertos 5100-5999).
- Cualquier vector que permita a un prompt de usuario modificar objetos fuera del alcance que aprobó explícitamente.

Quedan fuera de alcance los binarios de terceros distribuidos junto al proyecto (por ejemplo `d2.exe`) — esos reportes deben dirigirse al proyecto de origen correspondiente.
