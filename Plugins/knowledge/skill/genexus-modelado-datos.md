<!-- skill -->
# Modelado de datos con Transactions — Skill de Acción

Usar antes de proponer o ampliar transacciones (diseño de un modelo de datos, CRM, ERP, tablas, relaciones). Referencia: `genexus-modelado-datos-rag.md`.

## Reglas
1. **Mismo nombre = mismo dato** (relación universal). Un atributo que es clave de otra transacción es una clave foránea (FK) por el solo nombre.
2. GeneXus normaliza primero y decide solo qué se guarda: un atributo que ya se obtiene a través de una FK queda **inferido** (no está en la tabla), aunque lo hayas puesto en la transacción.
3. **FK por dos caminos:** si `A` tiene `BId` y `CId`, y `B` ya tiene `CId`, entonces `CId` en `A` queda inferido: es el de `B`. Vale también por cadenas (`A → B → D → C`) y cuando la otra FK es un subtipo (`A` tiene `ABId`, subtipo de `BId`): da subtipos propios a las claves que deben guardarse.
4. Si el dato de `A` puede ser distinto del de `B`, usa un **subtipo** (`create_subtype_group`); si debe ser el mismo, **quita** la FK directa (o déjala solo para mostrarla, sabiendo que no se guarda).
5. Dos referencias a la misma entidad en una transacción (origen/destino, jefe/empleado): siempre subtipos.
6. Atributos descriptivos de otra entidad (nombres, montos) en la transacción son inferidos a propósito: no crees uno nuevo con otro nombre.

## Secuencia
1. `get_context` y `list_objects_by_type(objectType: "Transaction")`; lee las existentes con `get_transaction_attributes` (marca `isInferred` y `nullable`; úsalo también para verificar el diseño tras aplicar).
2. Diseña y aplica la lista de chequeo.
3. `validate_plan`: si aparece el AVISO de claves inferidas, corrige (subtipo o quitar) y revalida antes de pedir aprobación. Si es intencional, díselo al usuario.
4. Grupos de subtipos en el mismo plan y antes de la transacción que los usa.

## Lista de chequeo (antes de mostrar el diseño)
- [ ] Cada FK usa exactamente el nombre de la clave referenciada (o un subtipo declarado).
- [ ] FK compuesta: están todos los atributos de la clave referenciada.
- [ ] Para cada FK `X` de cada transacción: ¿otra FK `Y` de la misma transacción lleva a una tabla (directa o indirecta) que ya tiene `X`? Si sí, subtipo o quitar.
- [ ] Lo mismo en subniveles, considerando las FK de la cabecera.
- [ ] Sin claves cruzadas (A es FK de B y B de A con la clave del otro): GeneXus une las tablas.
- [ ] Clave primaria mínima (sin atributos de más).
- [ ] Subnivel: su clave es la de la cabecera más la propia; no repitas atributos de la cabecera.
- [ ] Mismo significado = mismo nombre; distinto significado = distinto nombre.
