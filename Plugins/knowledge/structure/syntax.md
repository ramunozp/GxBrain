# Syntax — Reglas de sintaxis GeneXus
SourceCode: aplica a todos los objetos con codigo fuente
Keywords: PascalCase (For Each, EndIf, If, Where, Do While, EndFor, EndDo, Sub, EndSub)
Strings: comillas simples 'texto' o dobles "texto"
Comentarios: // para linea simple, /* */ para bloque
Variables: prefijo & obligatorio
Operadores: = (asignacion), == (comparacion), <> (distinto), >=, <=, >, <
Concatenacion: + para strings, espacio para campos
Llamadas: Call(obj), obj.Proc(), Udp()
Control de flujo: If/Else/EndIf, For Each/EndFor, Do While/EndDo, Case/EndCase
Parm(): multilinea con tab, parametros por posicion
Funciones numericas built-in reales: Abs, Round, Trunc, Mod, Max, Min. NO EXISTEN Sqrt() ni Power() — no inventar esos nombres.
Raiz cuadrada: usar el operador de potencia, &var ** 0.5 (no hay funcion Sqrt).
Potencia/exponente: operador ** (&base ** &exponente), no funcion Power().
Sin Parts propios — es una guia de sintaxis transversal
