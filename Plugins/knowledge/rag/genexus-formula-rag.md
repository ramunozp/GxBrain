<!-- creado por RAMP -->
# Formula RAG — GeneXus

## Definición
Las **fórmulas** calculan valores declarativamente sobre atributos (agregaciones y búsquedas), sin escribir `For Each`. Forma general: `Función(<atributo>, <condición>, <valor por defecto>)`.

## Agregación
| Fórmula | Sintaxis | Ejemplo |
|---|---|---|
| Average | `Average(<att>, <cond>, <default>)` | `Average(EmployeeSalary, EmployeeAge > 30 AND EmployeeAge < 40, 0)` |
| Count | `Count(<att>, <cond>, <default>)` | `Count(TaskId, TaskStatus = TaskStatusType.Open, 0)` |
| Sum | `Sum(<att>, <cond>, <default>)` | `Sum(OrderAmount, OrderStatus = OrderStatusType.Complete, 0)` |

## Búsqueda
| Fórmula | Sintaxis | Ejemplo |
|---|---|---|
| Find | `Find(<att>, <cond>, <default>)` | `Find(CustomerName, CustomerId = 123, '<none>')` |
| Max | `Max(<att>, <cond>, <default>, <salida>)` | `Max(ProductPrice, CategoryId = 12, "<none>", ProductName)` |
| Min | `Min(<att>, <cond>, <default>, <salida>)` | `Min(EmployeeSalary, DepartmentId = 3, "<none>", EmployeeName)` |

- `<default>`: valor si no hay coincidencia. `<salida>` (Max/Min): atributo cuyo valor se devuelve para el registro encontrado.
- Existencia: `Count(<att>, <cond>, 0) > 0`.

## Reglas
- Solo existen las fórmulas listadas; **nunca** usar `Exists` en una expresión o cláusula.
- `Average` (no `Avg`). La sintaxis `Sum(Venta.Monto, ...)` con prefijo de tabla, `Group` y `return ... group` de versiones anteriores no estaba verificada y se retiró.
- La condición se expresa sobre atributos reales de la KB.

## Fuente
Nexa `common-formulas.md`.
