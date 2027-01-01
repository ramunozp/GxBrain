<!-- creado por GxBrain -->
# Modelado de datos RAG — GeneXus

## Relación universal (URA)
GeneXus asume que un atributo tiene el mismo nombre en todas partes (`CustomerId` en `Customer` y en `Invoice`). Las relaciones se deducen de los nombres: incluir en una transacción la clave de otra crea una clave foránea (relación N a 1). Un nombre distinto es otro concepto, salvo que se declare subtipo.

## Normalización y tablas
- Las transacciones modelan la realidad; GeneXus deduce las tablas según nombres e identificadores, en tercera forma normal.
- Un nivel genera una tabla con los atributos que dependen de su clave. Los que se obtienen desde otra tabla no se guardan en ella.
- Transacciones paralelas (misma clave) comparten una tabla.
- Claves cruzadas entre dos transacciones pueden terminar en una sola tabla.

## Atributo almacenado e inferido
- **Almacenado:** está físicamente en la tabla base del nivel.
- **Inferido:** no está en las tablas base de la transacción sino en una relacionada; se obtiene a través de la FK (`CustomerName` en `Invoice` a partir de `CustomerId`).

Para revisar esto, `get_transaction_attributes` devuelve por atributo `isInferred` (`true` = GeneXus lo infiere, no es columna del nivel), `isForeignKey`, `isPrimaryKey`, `isFormula`, `isRedundant` y `nullable` (`Yes`, `No` o `Compatible`).

## Tabla extendida
La tabla base más todas las tablas alcanzables por relaciones N a 1, directas o indirectas. Ejemplo: `INVOICE → CUSTOMER → COUNTRY`; la extendida de `INVOICE` incluye las tres.

## Dos caminos a la misma tabla
Ejemplo: `Attraction` tiene `CountryId` y `CityId`; se le agrega `TourGuideId`, y `TourGuide` tiene `CountryId`. GeneXus entiende que el país se infiere por el guía: `CountryId` deja de ser FK y de estar en la tabla `ATTRACTION`. Si el país de la atracción es independiente del país del guía, hay que usar subtipos:
- Grupo con `AttractionCountryId : CountryId`, `AttractionCityId : CityId`, `AttractionCountryName : CountryName`.
- La transacción usa los subtipos; los objetos que usaban los atributos originales pueden requerir cambios.

Si el dato debe ser el mismo por ambos caminos, quita el atributo redundante (queda inferido igual).

## Subtipos
- Úsalos solo si hacen falta: varias relaciones a la misma entidad en una transacción (salida/llegada), autorreferencia (jefe de un empleado), restricciones de integridad no deseadas, especialización (`CustomerId : PersonId`).
- Los subtipos de un mismo grupo quedan asociados: desde `FlightDepartureAirportId` se infiere `FlightDepartureCountryName`.
- El grupo debe incluir los subtipos de todos los atributos de la clave referenciada.

## FK compuestas
Varios atributos forman la FK (`CountryId`, `CityId` hacia `CITY`). Con alguno anulable la referencia es débil: solo se controla cuando tiene valor.

## Niveles
Cada subnivel es una tabla cuya clave es la de la cabecera más la propia (`Country` / `City` genera `CountryCity` con `CountryId, CityId`). Para una relación muchos a muchos basta una transacción con subnivel más la transacción de la entidad del subnivel.

## Qué revisa validate_plan
Avisa (sin bloquear) cuando una FK de una transacción del plan también se alcanza por otra FK. También sigue la otra FK cuando es un subtipo (o subtipo de subtipo) de la clave, y entonces dice «puede quedar inferido»; se resuelve dando subtipos propios a las claves que deben guardarse. No analiza fórmulas ni redundancias declaradas.

## Fuentes
- https://docs.genexus.com/en/wiki?2213,When+to+use+Subtypes
- https://docs.genexus.com/en/wiki?22496,Inferred+attribute
- https://docs.genexus.com/en/wiki?6029,Extended+Table
- https://docs.genexus.com/en/wiki?42569,Transaction+levels
- https://docs.genexus.com/en/wiki?7642,Nullable+property+-+Attribute
- https://training.genexus.com/en/learning/pdf/transaction-design-and-normalization-an-encompassing-look-pdf
- https://training.genexus.com/en/learning/pdf/subtypes-multiple-references-and-specialization-pdf-6104941
