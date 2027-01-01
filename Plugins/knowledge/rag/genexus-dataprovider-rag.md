<!-- creado por RAMP -->
# DataProvider en GeneXus

## ¿Qué es un DataProvider?
Un DataProvider es un objeto declarativo que define consultas de datos. GeneXus genera automáticamente el código SQL a partir de su definición.

## Ejemplos concretos

### Qué va en cada parte (importante al escribir con las tools)
Los ejemplos de abajo muestran el objeto completo en texto. En la KB cada bloque se escribe por separado; nunca mandes `DataProvider <nombre> { … }`, `#Rules`, `#Variables` ni `#Properties` como código:

| Bloque del ejemplo | Dónde se escribe |
|---|---|
| Grupos y asignaciones | `set_part_content`, `SourcePart` |
| `#Rules` (`parm(...)`) | `set_part_content`, `RulesPart` |
| `#Variables` | `add_variable` / `add_sdt_variable` |
| `#Properties` (`Output`, `Collection`, `CollectionName`) | `update_object_property`, con los nombres `OutputSDT`, `OutputCollection`, `OutputCollectionName` |

`SourcePart` de un Data Provider que llena el SDT `Item` desde la Transaction `Trn`:
```
Item from Trn
{
    Nombre = TrnNombre
}
```
Un Data Provider no lleva `For each`, `New` ni `&var.Add()`: es declarativo.

### Estructura general
```
DataProvider <nombre>
{
    <grupo>
    {
        <asignaciones>
        <item> <cláusulas>
        {
            <elementos>
        }
    }

    #Rules
        parm(in: &pParametro);
    #End

    #Variables
        pParametro [ DataType = 'VarChar(64)' ]
    #End

    #Properties
        Output = "<SDT existente>"
    #End
}
```
- El grupo raíz corresponde a un SDT o BC existente (o a un grupo contenedor de colección cuyos ítems coinciden con un SDT o BC).
- Los elementos son asignaciones a miembros del SDT o propiedades del BC.
- Las variables van en `#Variables`, con `DataType` obligatorio.
- Las cláusulas van inmediatamente después del nombre del ítem, en este orden: `Output`, `From`, `Order`, `Unique`, `Using`, `Input`, `Where`.
- No se usan operadores de asignación abreviados (`+=`, `-=`, etc.).

### DataProvider con filtro y orden
```
DataProvider ListaVentas
{
    VentaCollectionItem Order (VentaFecha) Where VentaTotal >= 1000
    {
        VentaId = VentaId
        ClienteNombre = ClienteNombre
        VentaTotal = VentaTotal
    }

    #Rules
    #End

    #Variables
    #End

    #Properties
        Output = "VentaCollection"
    #End
}
```
En `Order`, el criterio entre paréntesis indica orden descendente.

### DataProvider con DataSelector
```
DataProvider ListaVentasActivas
{
    VentaCollectionItem Using VentasVigentes()
    Where &pTipo = 'A'
    {
        VentaId = VentaId
        VentaTotal = VentaTotal
    }

    #Rules
        parm(in: &pTipo);
    #End

    #Variables
        pTipo [ DataType = 'VarChar(64)' ]
    #End

    #Properties
        Output = "VentaCollection"
    #End
}
```
El parámetro se declara en `#Rules` con `parm(in: ...)` y en `#Variables` con su `DataType`.

### Cláusulas de recuperación

- `Where <condiciones>`: filtra registros; puede repetirse (se combinan con AND).
- `Order <criterios>`: ordena en el orden de aparición; entre paréntesis = descendente.
- `Unique <atributos>`: exige valores únicos por esos atributos.
- `Using <DataSelectors>`: aplica uno o más DataSelector; si el DataSelector ya cubre `Where` u `Order`, esas cláusulas se omiten.
- `Input <var> in <colección>` o `Input <var> = <inicio> to <fin> [step <paso>]`: itera.
- `From <transacciones>`: transacciones base; se omite si la base está implícita.

### Output (cantidad de resultados)

- `[Default]`: el grupo se emite solo si no existe un grupo previo con el mismo nombre.
- `[NoOutput]`: no emite el grupo; solo sus subelementos.
- `[OutputIfDetail]`: emite la colección con cabecera y líneas de detalle.
- `[Count = N]` y `[Skip = M]`: limitan resultados; se puede usar uno o ambos.
- `[One]`: devuelve solo el primer registro.
- Solo se permite un `Output` por grupo.

### Agregación

Las agregaciones se escriben con fórmulas (`Sum`, `Count`, `Average`, `Find`, `Max`, `Min`) dentro de los elementos. Ver el RAG de fórmulas. La referencia no define `GROUP BY`, `HAVING` ni `JOIN` para DataProvider.

## Relación con Otros Conceptos GeneXus

Los DataProviders se integran con varios componentes de la plataforma GeneXus:

- **Transacciones**: Los DataProviders consultan datos de transacciones existentes
- **SDTs**: Los resultados pueden estructurarse utilizando SDTs para mayor legibilidad y reutilización
- **Procedures**: Los DataProviders se utilizan comúnmente dentro de Procedures para obtener datos
- **Web Panels**: Los resultados de DataProviders pueden mostrarse directamente en grids o usarse para poblar controles
- **Business Components**: Aunque los BC proporcionan acceso a datos, los DataProviders ofrecen una alternativa más flexible para consultas complejas
- **Reportes**: Los DataProviders son frecuentemente utilizados como fuente de datos para reportes

## Fuente
Referencia de GeneXus 18, objeto DataProvider.

