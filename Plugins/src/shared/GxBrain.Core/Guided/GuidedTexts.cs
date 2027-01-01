using System;
using System.Collections.Generic;

namespace GxBrain.Core.Guided
{
    /// <summary>
    /// Rótulos fijos de la guía y de las comprobaciones, en es / en / pt. Funciones puras, sin estado.
    /// Los mensajes de estado del chat están en Msg; aquí solo lo que compone el texto de la guía.
    /// </summary>
    public static class GuidedTexts
    {
        private static string Pick(string language, string es, string en, string pt)
        {
            if (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)) return en;
            if (string.Equals(language, "pt", StringComparison.OrdinalIgnoreCase)) return pt;
            return es;
        }

        public static string Title(string l) => Pick(l,
            "Guía para hacer el plan a mano en GeneXus",
            "Guide to make the plan by hand in GeneXus",
            "Guia para fazer o plano à mão no GeneXus");

        public static string ReviewNote(string l) => Pick(l,
            "_Revisado leyendo la KB; GeneXus todavía no lo compiló._",
            "_Checked by reading the KB; GeneXus has not compiled it yet._",
            "_Verificado lendo a KB; o GeneXus ainda não o compilou._");

        public static string NoSteps(string l) => Pick(l,
            "El plan no tiene acciones: no hay pasos que hacer.",
            "The plan has no actions: there are no steps to do.",
            "O plano não tem ações: não há passos a fazer.");

        // Categorías de sección (orden fijo lo decide GuidedSectionPlanner).
        public static string CategoryModule(string l) => Pick(l, "Módulo", "Module", "Módulo");
        public static string CategoryDomain(string l) => Pick(l, "Dominio", "Domain", "Domínio");
        public static string CategoryOther(string l) => Pick(l, "Otro objeto", "Other object", "Outro objeto");
        public static string CategoryTransaction(string l) => Pick(l, "Transacción", "Transaction", "Transação");
        public static string CategoryGroup(string l) => Pick(l, "Grupo de subtipos", "Subtype group", "Grupo de subtipos");
        public static string CategoryProcedure(string l) => Pick(l, "Procedimiento", "Procedure", "Procedimento");
        public static string CategoryScreen(string l) => Pick(l, "Pantalla", "Screen", "Tela");
        public static string CategoryExistingAttribute(string l) => Pick(l, "Atributo existente", "Existing attribute", "Atributo existente");
        public static string CategoryOtherActions(string l) => Pick(l, "Otras acciones", "Other actions", "Outras ações");

        // Creación de objetos.
        public static string WhereInModule(string l, string module) => Pick(l,
            $"En KB Explorer, clic derecho sobre el módulo `{module}` → New → Object.",
            $"In KB Explorer, right-click the module `{module}` → New → Object.",
            $"No KB Explorer, clique com o botão direito no módulo `{module}` → New → Object.");

        public static string WhereInKb(string l) => Pick(l,
            "En KB Explorer, clic derecho sobre la KB → New → Module.",
            "In KB Explorer, right-click the KB → New → Module.",
            "No KB Explorer, clique com o botão direito na KB → New → Module.");

        public static string FieldType(string l) => Pick(l, "Tipo", "Type", "Tipo");
        public static string FieldName(string l) => Pick(l, "Nombre", "Name", "Nome");
        public static string FieldDescription(string l) => Pick(l, "Descripción", "Description", "Descrição");
        public static string FieldModule(string l) => Pick(l, "Módulo", "Module", "Módulo");
        public static string FieldDataType(string l) => Pick(l, "Tipo de dato", "Data type", "Tipo de dado");

        // Tablas.
        public static string ColAttribute(string l) => Pick(l, "Atributo", "Attribute", "Atributo");
        public static string ColLevel(string l) => Pick(l, "Nivel", "Level", "Nível");
        public static string ColType(string l) => Pick(l, "Tipo", "Type", "Tipo");
        public static string ColKey(string l) => Pick(l, "Clave", "Key", "Chave");
        public static string ColNullable(string l) => Pick(l, "Admite nulos", "Nullable", "Admite nulos");
        public static string ColBasedOn(string l) => Pick(l, "Basado en", "Based on", "Baseado em");
        public static string ColTitle(string l) => Pick(l, "Título", "Title", "Título");
        public static string ColDescription(string l) => Pick(l, "Descripción", "Description", "Descrição");
        public static string ColIndex(string l) => Pick(l, "Índice", "Index", "Índice");

        // Primera columna de la tabla de niveles: no puede llamarse "Índice" (se confunde con la tabla de índices).
        public static string ColLevelNumber(string l) => Pick(l, "Nº de nivel", "Level no.", "Nº de nível");
        public static string ColLevelName(string l) => Pick(l, "Nivel", "Level", "Nível");
        public static string ColParent(string l) => Pick(l, "Padre", "Parent", "Pai");
        public static string ColColumns(string l) => Pick(l, "Columnas", "Columns", "Colunas");
        public static string ColUnique(string l) => Pick(l, "Único", "Unique", "Único");
        public static string ColVariable(string l) => Pick(l, "Variable", "Variable", "Variável");
        public static string ColVarType(string l) => Pick(l, "Tipo o basada en", "Type or based on", "Tipo ou baseada em");
        public static string ColItem(string l) => Pick(l, "Ítem", "Item", "Item");
        public static string ColSubtype(string l) => Pick(l, "Subtipo", "Subtype", "Subtipo");
        public static string ColSupertype(string l) => Pick(l, "Supertipo", "Supertype", "Supertipo");
        public static string ColProperty(string l) => Pick(l, "Propiedad", "Property", "Propriedade");
        public static string ColValue(string l) => Pick(l, "Valor", "Value", "Valor");
        public static string ColControl(string l) => Pick(l, "Control", "Control", "Controle");
        public static string ColLabel(string l) => Pick(l, "Etiqueta", "Label", "Rótulo");
        public static string ColRelation(string l) => Pick(l, "Clave de nivel", "Level key", "Chave do nível");

        // Valores de celda.
        public static string Yes(string l) => Pick(l, "Sí", "Yes", "Sim");
        public static string No(string l) => Pick(l, "No", "No", "Não");
        public static string BaseLevel(string l) => Pick(l, "Base", "Base", "Base");
        public static string ReferenceNotCreated(string l) => Pick(l,
            "referencia a uno existente (no se crea)", "reference to an existing one (not created)", "referência a um existente (não é criado)");
        public static string Autonumber(string l) => Pick(l, "autonumérico", "autonumber", "autonumerado");
        public static string BasedOnAttribute(string l, string name) => Pick(l,
            $"basada en `{name}`", $"based on `{name}`", $"baseada em `{name}`");
        public static string SdtVariable(string l, string sdt, string module, bool collection) => Pick(l,
            $"SDT `{sdt}` del módulo `{module}`" + (collection ? " (colección)" : ""),
            $"SDT `{sdt}` of module `{module}`" + (collection ? " (collection)" : ""),
            $"SDT `{sdt}` do módulo `{module}`" + (collection ? " (coleção)" : ""));
        public static string CycleTitle(string l) => Pick(l,
            "Último paso: código que depende de un objeto que todavía no existe",
            "Last step: code that depends on an object that does not exist yet",
            "Último passo: código que depende de um objeto que ainda não existe");
        public static string CycleReason(string l, string owner, string callee) => Pick(l,
            $"`{owner}` llama a `{callee}` y `{callee}` usa `{owner}`: no se puede crear el código de `{owner}` que llama a `{callee}` antes de que exista. Por eso `{owner}` se crea primero sin ese código, después se crea `{callee}` y al final se pega aquí.",
            $"`{owner}` calls `{callee}` and `{callee}` uses `{owner}`: the code of `{owner}` that calls `{callee}` cannot be created before it exists. So `{owner}` is created first without that code, then `{callee}` is created, and the code is pasted here at the end.",
            $"`{owner}` chama `{callee}` e `{callee}` usa `{owner}`: o código de `{owner}` que chama `{callee}` não pode ser criado antes de existir. Por isso `{owner}` é criado primeiro sem esse código, depois `{callee}` e o código é colado aqui no fim.");
        public static string TitleNote(string l) => Pick(l,
            "La columna «Título» fija a la vez la propiedad Column title y ContextualTitle del atributo.",
            "The «Title» column sets both the Column title and ContextualTitle properties of the attribute.",
            "A coluna «Título» define ao mesmo tempo a propriedade Column title e ContextualTitle do atributo.");
        public static string ReferenceNote(string l) => Pick(l,
            "Los atributos sin tipo son referencias a atributos que ya existen: no se crean, solo se enlazan.",
            "Attributes without a type are references to attributes that already exist: they are not created, only linked.",
            "Os atributos sem tipo são referências a atributos que já existem: não são criados, só ligados.");

        // Pasos de código y formulario.
        public static string CodeIn(string l, string section) => Pick(l,
            $"Pegar en la sección **{section}**:",
            $"Paste in the **{section}** section:",
            $"Colar na seção **{section}**:");

        public static string CodeBefore(string l) => Pick(l, "**Antes**", "**Before**", "**Antes**");
        public static string CodeAfter(string l) => Pick(l, "**Después**", "**After**", "**Depois**");

        public static string EventLabel(string l, string name) => Pick(l,
            $"Evento `{name}`: pegar en la sección **Events**:",
            $"Event `{name}`: paste in the **Events** section:",
            $"Evento `{name}`: colar na seção **Events**:");

        public static string RuleLabel(string l) => Pick(l,
            "Regla: pegar en la sección **Rules**:",
            "Rule: paste in the **Rules** section:",
            "Regra: colar na seção **Rules**:");

        public static string FormLabel(string l) => Pick(l,
            "Formulario: arma los controles en el diseñador de GeneXus; no pegues el XML. Controles:",
            "Form: build the controls in the GeneXus designer; do not paste the XML. Controls:",
            "Formulário: monte os controles no designer do GeneXus; não cole o XML. Controles:");

        public static string FormNoControls(string l) => Pick(l,
            "No se reconocieron controles en el formulario: revísalo en el diseñador.",
            "No controls were recognized in the form: check it in the designer.",
            "Não foram reconhecidos controles no formulário: confira no designer.");

        public static string UnknownAction(string l, string tool) => Pick(l,
            $"Acción `{tool}`: la guía no la reconoce; hazla a mano con estos parámetros:",
            $"Action `{tool}`: the guide does not recognize it; do it by hand with these parameters:",
            $"Ação `{tool}`: o guia não a reconhece; faça-a à mão com estes parâmetros:");

        public static string ObjectHeader(string l, string category, string name) => Pick(l,
            $"{category} `{name}`", $"{category} `{name}`", $"{category} `{name}`");

        public static string ObjectHeaderNoName(string l, string category) => Pick(l,
            $"{category}", $"{category}", $"{category}");

        public static string CreateBullet(string l, string type, string name) => Pick(l,
            $"Crear el objeto **{type}** `{name}`.",
            $"Create the **{type}** object `{name}`.",
            $"Criar o objeto **{type}** `{name}`.");

        public static string Creator(string l, string type) => Pick(l, $"Tipo: `{type}`", $"Type: `{type}`", $"Tipo: `{type}`");

        // Comprobaciones (texto corto para el usuario).
        public static string CheckObjectExists(string l, string type, string name) => Pick(l,
            $"Existe el objeto {type} `{name}`.", $"The {type} object `{name}` exists.", $"Existe o objeto {type} `{name}`.");

        public static string CheckAttributeInTransaction(string l, string attr, string trn, string level) => Pick(l,
            $"El atributo `{attr}` está en la transacción `{trn}`" + (level == null ? "." : $", nivel `{level}`."),
            $"The attribute `{attr}` is in the transaction `{trn}`" + (level == null ? "." : $", level `{level}`."),
            $"O atributo `{attr}` está na transação `{trn}`" + (level == null ? "." : $", nível `{level}`."));

        public static string CheckLevelInTransaction(string l, string level, string trn) => Pick(l,
            $"El nivel `{level}` existe en la transacción `{trn}`.",
            $"The level `{level}` exists in the transaction `{trn}`.",
            $"O nível `{level}` existe na transação `{trn}`.");

        public static string CheckVariableExists(string l, string variable, string obj) => Pick(l,
            $"La variable `{variable}` existe en `{obj}`.",
            $"The variable `{variable}` exists in `{obj}`.",
            $"A variável `{variable}` existe em `{obj}`.");

        public static string CheckPropertyValue(string l, string prop, string value, string obj) => Pick(l,
            $"En `{obj}`, la propiedad `{prop}` vale `{value}`.",
            $"In `{obj}`, the property `{prop}` is `{value}`.",
            $"Em `{obj}`, a propriedade `{prop}` vale `{value}`.");

        public static string CheckCodeInPart(string l, string part, string obj) => Pick(l,
            $"El código de `{part}` en `{obj}` está escrito.",
            $"The code in `{part}` of `{obj}` is written.",
            $"O código de `{part}` em `{obj}` está escrito.");

        public static string CheckEventPresent(string l, string evt, string obj) => Pick(l,
            $"El evento `{evt}` existe en `{obj}`.",
            $"The event `{evt}` exists in `{obj}`.",
            $"O evento `{evt}` existe em `{obj}`.");

        public static string CheckIndexExists(string l, string index, string trn) => Pick(l,
            $"Existe el índice `{index}` en `{trn}`.",
            $"The index `{index}` exists in `{trn}`.",
            $"Existe o índice `{index}` em `{trn}`.");

        public static string CheckSubtypeInGroup(string l, string sub, string super, string group) => Pick(l,
            $"El subtipo `{sub}` (supertipo `{super}`) está en el grupo `{group}`.",
            $"The subtype `{sub}` (supertype `{super}`) is in the group `{group}`.",
            $"O subtipo `{sub}` (supertipo `{super}`) está no grupo `{group}`.");

        public static string CheckObjectAbsent(string l, string type, string name) => Pick(l,
            $"No existe el objeto {type} `{name}`.", $"The {type} object `{name}` does not exist.", $"Não existe o objeto {type} `{name}`.");

        public static string CheckObjectInFolder(string l, string name, string folder) => Pick(l,
            $"El objeto `{name}` está en `{folder}`.", $"The object `{name}` is in `{folder}`.", $"O objeto `{name}` está em `{folder}`.");

        public static string CheckSdtItem(string l, string item, string sdt) => Pick(l,
            $"El ítem `{item}` existe en el SDT `{sdt}`.", $"The item `{item}` exists in the SDT `{sdt}`.", $"O item `{item}` existe no SDT `{sdt}`.");

        public static string CheckSdtLevel(string l, string level, string sdt) => Pick(l,
            $"El nivel `{level}` existe en el SDT `{sdt}`.", $"The level `{level}` exists in the SDT `{sdt}`.", $"O nível `{level}` existe no SDT `{sdt}`.");

        public static string CheckVariableType(string l, string variable, string obj) => Pick(l,
            $"La variable `{variable}` de `{obj}` tiene el tipo del plan.", $"The variable `{variable}` of `{obj}` has the type in the plan.", $"A variável `{variable}` de `{obj}` tem o tipo do plano.");

        public static string CheckVariableDescription(string l, string variable, string obj) => Pick(l,
            $"La descripción de la variable `{variable}` en `{obj}` es la del plan.", $"The description of the variable `{variable}` in `{obj}` is the one in the plan.", $"A descrição da variável `{variable}` em `{obj}` é a do plano.");

        public static string CheckFormControls(string l, string obj) => Pick(l,
            $"Los controles del formulario de `{obj}` están escritos.", $"The form controls of `{obj}` are written.", $"Os controles do formulário de `{obj}` estão escritos.");

        // Nombre mostrado para el control de tipo «data» en la guía de formularios.
        public static string ControlField(string l) => Pick(l, "Campo", "Field", "Campo");

        // Revisión con solo lectura: un objeto que el plan crea y no existe, en una sola línea con lo que lleva dentro.
        public static string ObjectToCreate(string l, string type, string name, IList<string> parts)
        {
            var head = Pick(l, "Falta crear", "Missing: create", "Falta criar") + " " + type + " `" + name + "`";
            if (parts == null || parts.Count == 0) return head;
            return head + Pick(l, " (con ", " (with ", " (com ") + JoinParts(l, parts) + ")";
        }

        // Cantidad de algo que lleva un objeto: «sus 8 atributos», «its 8 attributes», «seus 8 atributos».
        public static string PartCounted(string l, string kind, int n)
        {
            if (kind == "variable") return Counted(l, n, "variable", "variables", "variable", "variables", "variável", "variáveis");
            if (kind == "level") return Counted(l, n, "nivel", "niveles", "level", "levels", "nível", "níveis");
            if (kind == "index") return Counted(l, n, "índice", "índices", "index", "indexes", "índice", "índices");
            return Counted(l, n, "atributo", "atributos", "attribute", "attributes", "atributo", "atributos");
        }

        // «sus 8 atributos» / «su 1 atributo» / «its 8 attributes» / «seus 8 atributos».
        private static string Counted(string l, int n, string es1, string esN, string en1, string enN, string pt1, string ptN)
        {
            bool one = n == 1;
            return Pick(l,
                (one ? "su " : "sus ") + n + " " + (one ? es1 : esN),
                "its " + n + " " + (one ? en1 : enN),
                (one ? "seu " : "seus ") + n + " " + (one ? pt1 : ptN));
        }

        // Partes sin cantidad: «sus reglas», «its rules», «seu código».
        public static string PartPlain(string l, string kind)
        {
            if (kind == "rules") return Pick(l, "sus reglas", "its rules", "suas regras");
            if (kind == "events") return Pick(l, "sus eventos", "its events", "seus eventos");
            if (kind == "code") return Pick(l, "su código", "its code", "seu código");
            return Pick(l, "su formulario", "its form", "seu formulário");
        }

        private static string JoinParts(string l, IList<string> parts)
        {
            if (parts.Count == 1) return parts[0];
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < parts.Count - 1; i++) sb.Append(i == 0 ? "" : ", ").Append(parts[i]);
            return sb.Append(Pick(l, " y ", " and ", " e ")).Append(parts[parts.Count - 1]).ToString();
        }

        // Acción que no se puede leer desde la KB: nunca se da por hecha en silencio.
        public static string CheckUnverifiable(string l, string tool, string obj) => Pick(l,
            $"`{tool}`" + (obj == null ? "" : $" sobre `{obj}`") + ": no lo puedo comprobar: confírmalo tú.",
            $"`{tool}`" + (obj == null ? "" : $" on `{obj}`") + ": I cannot check it: please confirm it yourself.",
            $"`{tool}`" + (obj == null ? "" : $" sobre `{obj}`") + ": não consigo comprovar: confirme você mesmo.");
    }
}
