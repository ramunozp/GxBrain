<!-- creado por RAMP -->
# Language RAG — GeneXus Localization

## Definicion
GeneXus soporta multiples idiomas en la misma KB. Los textos se definen en el objeto Language.

## Objetos relacionados
- **Language**: Define idiomas disponibles
- **Message**: Textos localizados por clave
- **Pattern:Chatbot**: Interacciones en lenguaje natural

## Estructura de Message
| Campo | Descripcion |
|-------|-------------|
| Id | Clave unica del mensaje |
| Text | Texto en idioma base |
| Translations | Textos en otros idiomas |

## Reglas TDD
- Cada Message tiene clave unica
- Todos los idiomas tienen traduccion completa
- No usar textos hardcoded en codigo

## Buenas practicas
- Usar prefijos por modulo: `CUST_`, `PROD_`, `ERR_`
- Externalizar todos los textos visibles al usuario
- Mantener coherencia terminologica
- Probar con ChangeLanguage()

## Ejemplo
```genexus
msg('CUST_SAVE_SUCCESS', &'CustomerName)
```

## Keywords
Language, Message, Translation, Localization, Culture, ChangeLanguage, msg, MultiLanguage