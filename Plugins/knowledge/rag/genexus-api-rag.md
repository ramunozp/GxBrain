<!-- creado por RAMP -->
# Servicios REST en GeneXus: Fundamentos Teóricos

## ¿Qué es un Servicio REST?

Un servicio REST (Representational State Transfer) es una arquitectura de software para sistemas distribuidos que utiliza el protocolo HTTP como medio de comunicación. En el contexto de GeneXus, un servicio REST permite exponer procedimientos y funcionalidades de la Knowledge Base como servicios web que pueden ser consumidos por aplicaciones externas mediante solicitudes HTTP estándar.

## Principios REST

Los servicios REST se basan en varios principios fundamentales:

1. **Arquitectura Cliente-Servidor**: Separación de responsabilidades entre el cliente que solicita el servicio y el servidor que lo provee.
2. **Sin Estado (Stateless)**: Cada solicitud del cliente al servidor debe contener toda la información necesaria para comprender y procesar la solicitud.
3. **Cacheo**: Las respuestas deben definirse como cacheables o no cacheables para mejorar el rendimiento.
4. **Interfaz Uniforme**: Simplifica y desacopla la arquitectura, permitiendo que cada parte evolucione de forma independiente.
5. **Sistema en Capas**: Permite que la arquitectura esté compuesta por capas jerárquicas donde cada componente solo puede ver la capa con la que interactúa inmediatamente.

## Verbos HTTP y sus Significados

En los servicios REST, los verbos HTTP tienen semántica específica:

- **GET**: Recuperar una representación de un recurso. Debe ser seguro e idempotente.
- **POST**: Crear un nuevo recurso o enviar datos para ser procesados.
- **PUT**: Actualizar un recurso existente o crear uno si no existe (idempotente).
- **DELETE**: Eliminar un recurso especificado.
- **PATCH**: Aplicar modificaciones parciales a un recurso.
- **HEAD**: Similar a GET pero solo devuelve los encabezados de la respuesta.
- **OPTIONS**: Describir las opciones de comunicación para el recurso objetivo.

## Códigos de Estado HTTP

Los servicios REST utilizan códigos de estado HTTP para indicar el resultado de una solicitud:

- **2xx Éxito**: La solicitud fue recibida, comprendida y aceptada.
  - 200 OK: La solicitud se ha cumplido correctamente.
  - 201 Created: Se ha creado un nuevo recurso.
  - 204 No Content: El servidor ha cumplido la solicitud pero no necesita devolver ningún cuerpo de respuesta.

- **4xx Error del Cliente**: La solicitud contiene sintaxis incorrecta o no puede ser cumplida.
  - 400 Bad Request: El servidor no puede comprender la solicitud debido a sintaxis incorrecta.
  - 401 Unauthorized: La solicitud requiere autenticación de usuario.
  - 403 Forbidden: El servidor comprende la solicitud pero se niega a autorizarla.
  - 404 Not Found: El servidor no puede encontrar el recurso solicitado.
  - 409 Conflict: La solicitud no pudo ser procesada debido a un conflicto en el estado actual del recurso.

- **5xx Error del Servidor**: El servidor falló al cumplir una solicitud aparentemente válida.
  - 500 Internal Server Error: El encontró una condición inesperada que le impidió cumplir con la solicitud.
  - 503 Service Unavailable: El servidor actualmente no puede manejar la solicitud debido a una sobrecarga temporal o mantenimiento.

## Transferencia de Datos

Los servicios REST normalmente utilizan JSON (JavaScript Object Notation) como formato para la transferencia de datos debido a su:
- Legibilidad tanto para humanos como para máquinas
- Ligereza en comparación con XML
- Soporte nativo en la mayoría de los lenguajes de programación
- Facilidad de parseo y generación

## Seguridad en Servicios REST

La protección de servicios REST es crucial y se puede implementar mediante varios mecanismos:

- **Autenticación**: Verificar la identidad del usuario que realiza la solicitud (por ejemplo, mediante tokens JWT, claves API, o credenciales de usuario/contraseña).
- **Autorización**: Determinar qué acciones está permitido realizar un usuario autenticado en un recurso específico.
- **Cifrado**: Utilizar HTTPS (TLS/SSL) para cifrar la comunicación entre cliente y servidor.
- **Validación de Entrada**: Sanitizar y validar todos los datos recibidos para prevenir inyecciones y otros ataques.

## Relación con Otros Conceptos GeneXus

Los servicios REST en GeneXus se integran con varios componentes de la plataforma:

- **Procedures**: Contienen la lógica de negocio que el API Object invoca (un servicio delega en ellos; no son el servicio).
- **SDTs (Structured Data Types)**: Se utilizan para definir la estructura de los datos que se intercambian en las solicitudes y respuestas.
- **Manejo de Errores**: El API Object define `RestCode` (código HTTP de respuesta) como variable de objeto; `RestCode` no se declara en Procedures.
- **Seguridad**: GeneXus permite integrar servicios REST con sistemas de seguridad como GAM (GeneXus Access Manager) mediante anotaciones de seguridad.

Este conocimiento teórico proporciona la base necesaria para comprender y aplicar efectivamente las técnicas operativas detalladas en el skill correspondiente para crear y consumir servicios REST en GeneXus.