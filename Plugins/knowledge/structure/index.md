# Index — Reglas estructurales de bases de datos
SourceCode: definidos en Transaction via reglas (Index) o Table via IndexPart
Mejoran rendimiento de queries sobre campos especificos
Definicion: en Transaction (regla Index nombre (atributos)), en Table (IndexPart)
SDK Part: IndexPart en Transaction (accedido via table_manage_index en Table)
Tipos: ForeignKey (obligatorio para claves foraneas), Unique (valores unicos), Index (rendimiento general)
Nombrado: prefijo idx_<tabla>_<campo>
Buenas practicas: FK con indice, campos mas selectivos primero en indices compuestos, evitar indices redundantes
Sin Parts propios — es una funcionalidad de Transaction/Table
