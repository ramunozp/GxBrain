using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>Un control GeneXus: su elemento en el GxMultiForm, atributos clave, clases aplicables y ejemplo.</summary>
    public class ControlInfo
    {
        public string Name { get; set; }              // nombre lógico del control
        public string FormElement { get; set; }       // elemento en el WebForm (GxMultiForm)
        public string KeyAttributes { get; set; }     // atributos clave del elemento
        public List<string> ApplicableClasses { get; set; } = new List<string>();
        public string Example { get; set; }           // snippet GxMultiForm de uso
        public bool Confirmed { get; set; }            // true = visto en un form real (dump EmpresaWW)
        public string Source { get; set; }             // origen de la info
    }

    /// <summary>
    /// Catálogo GLOBAL de controles GeneXus: el "vocabulario" que el LLM usa para armar pantallas.
    /// Grounded en el dump real del WebForm de EmpresaWW (Confirmed=true) + enum GxControlType.
    /// Los no confirmados se afinan dumpeando un form que los use (catálogo extensible).
    /// </summary>
    public static class ControlCatalog
    {
        public static readonly List<ControlInfo> Controls = new List<ControlInfo>
        {
            new ControlInfo { Name="Table", FormElement="<table>", Confirmed=true, Source="EmpresaWW dump",
                KeyAttributes="controlName, tableType (Responsive|Flex), class, responsiveSizes, flexDirection, flexWrap",
                ApplicableClasses=new List<string>{ "Table" },
                Example="<table controlName=\"T1\" tableType=\"Responsive\" class=\"Table\"><row><cell>...</cell></row></table>" },
            new ControlInfo { Name="Row", FormElement="<row>", Confirmed=true, Source="EmpresaWW dump",
                KeyAttributes="(contenedor de cells)", ApplicableClasses=new List<string>{ "GridRow" },
                Example="<row><cell>...</cell></row>" },
            new ControlInfo { Name="Cell", FormElement="<cell>", Confirmed=true, Source="EmpresaWW dump",
                KeyAttributes="cellClass, flexGrow, alignSelf", ApplicableClasses=new List<string>{ "TableCell" },
                Example="<cell cellClass=\"TableCell\">...</cell>" },
            new ControlInfo { Name="Attribute/Variable", FormElement="<data>", Confirmed=true, Source="dump home + EmpresaWW",
                KeyAttributes="attribute: NombreAtt (atributo) o &Var (variable). class, labelPosition(None), inviteMessage. " +
                              "Para campo de SDT: attribute=\"&ColVar\" + fieldSpecifier=\"item(0).campo\" (anidado: item(0).Sub.item(0).campo).",
                ApplicableClasses=new List<string>{ "Attribute" },
                Example="<data attribute=\"&amp;HolaMundo\" labelPosition=\"None\" />  |  SDT: <data attribute=\"&amp;Items\" fieldSpecifier=\"item(0).title\" labelPosition=\"None\" />" },
            new ControlInfo { Name="Button/Action", FormElement="<action>", Confirmed=true, Source="EmpresaWW dump",
                KeyAttributes="controlName, caption, onClickEvent, class",
                ApplicableClasses=new List<string>{ "Button" },
                Example="<action controlName=\"BtnInsert\" caption=\"Insertar\" onClickEvent=\"'DoInsert'\" class=\"Button\" />" },
            new ControlInfo { Name="ActionGroup", FormElement="<actiongroup>", Confirmed=true, Source="EmpresaWW dump",
                KeyAttributes="controlName, class (+ <actionGroup> con <item><action/></item> en sección actionGroups)",
                ApplicableClasses=new List<string>{ "ActionGroup", "ActionGroupItem" },
                Example="<actiongroup controlName=\"AG1\" class=\"ActionGroup\" />" },
            new ControlInfo { Name="Grid", FormElement="<simplegrid>", Confirmed=true, Source="EmpresaWW dump",
                KeyAttributes="controlName, class; columnas: <item attribute=\"Att\" titleExp=\"...\" class=\"...\" />",
                ApplicableClasses=new List<string>{ "Grid", "GridColumn", "GridRow" },
                Example="<simplegrid controlName=\"Grid\" class=\"Grid\"><item attribute=\"EmpresaNombre\" titleExp=\"Nombre\" class=\"GridColumn\" /></simplegrid>" },
            new ControlInfo { Name="ErrorViewer", FormElement="<errorviewer>", Confirmed=true, Source="EmpresaWW dump",
                KeyAttributes="controlName, class", ApplicableClasses=new List<string>{ "ErrorViewer", "ErrorViewerLine" },
                Example="<errorviewer controlName=\"ErrorViewer\" class=\"ErrorViewer\" />" },
            new ControlInfo { Name="UserControl (ucw)", FormElement="<ucw>", Confirmed=true, Source="dump home + EmpresaWW",
                KeyAttributes="gxControlType (hash del UC, sacar de un dump), props vía PATTERN_ELEMENT_CUSTOM_PROPERTIES (ControlName, Class, etc.). " +
                              "gxControlType conocidos: Sidebar Unanimo=-1054227045, Alert=195742647.",
                ApplicableClasses=new List<string>{ },
                Example="<ucw gxControlType=\"195742647\" PATTERN_ELEMENT_CUSTOM_PROPERTIES=\"&lt;Properties&gt;&lt;Property&gt;&lt;Name&gt;ControlName&lt;/Name&gt;&lt;Value&gt;Alert1&lt;/Value&gt;&lt;/Property&gt;&lt;/Properties&gt;\" />" },
            new ControlInfo { Name="Html", FormElement="<html>", Confirmed=true, Source="EmpresaWW dump",
                KeyAttributes="controlName, formId", ApplicableClasses=new List<string>{ },
                Example="<html controlName=\"Html_Bottom\" formId=\"2\" />" },
            new ControlInfo { Name="TextBlock", FormElement="<textblock>", Confirmed=true, Source="render real + WWP DynamicForms.xml",
                KeyAttributes="controlName, caption, class. ICONO/HTML: caption con &lt;i class=\"fas fa-X\"&gt; + PATTERN_ELEMENT_CUSTOM_PROPERTIES GxFormat=HTML (sino GeneXus escapa el HTML). Evento click: prop Event='DoX'.",
                ApplicableClasses=new List<string>{ "TextBlock" },
                Example="<textblock controlName=\"Tb1\" class=\"TextBlock\" caption=\"Título\" />  |  ICONO: <textblock controlName=\"Ico\" caption=\"&lt;i class=&quot;fas fa-users&quot;&gt;&lt;/i&gt;\" PATTERN_ELEMENT_CUSTOM_PROPERTIES=\"&lt;Properties&gt;&lt;Property&gt;&lt;Name&gt;GxFormat&lt;/Name&gt;&lt;Value&gt;HTML&lt;/Value&gt;&lt;/Property&gt;&lt;/Properties&gt;\" />" },
            new ControlInfo { Name="Image", FormElement="<image>", Confirmed=false, Source="convención GeneXus (verificar con dump)",
                KeyAttributes="controlName, class, image", ApplicableClasses=new List<string>{ "Image" },
                Example="<image controlName=\"Img1\" class=\"Image\" />" },
            new ControlInfo { Name="Component/WebComponent", FormElement="<component>", Confirmed=true, Source="dump home + WWP",
                KeyAttributes="controlName; webObject=\"<guid>-<Nombre>\" referencia un Web Component de la KB. " +
                              "Sin webObject (controlName=WCChildren) = placeholder de hijos dinámicos. UC con gxControlType → usar <ucw>.",
                ApplicableClasses=new List<string>{ },
                Example="<component controlName=\"Component1\" webObject=\"c9584656-...-WebComponent_ejemplo\" />" },
            new ControlInfo { Name="Grid", FormElement="<grid>", Confirmed=true, Source="dump home",
                KeyAttributes="controlName; contiene un <table> = TEMPLATE de fila (las columnas son <cell><data/></cell>). " +
                              "Sobre ATRIBUTOS: <data attribute=\"x\"/> (tabla base inferida). Sobre SDT COLECCIÓN: grid con " +
                              "collection=\"&amp;ColVar\" + columnas <data attribute=\"&amp;ColVar\" fieldSpecifier=\"item(0).campo\"/>. " +
                              "Sub-colecciones: <grid collection=\"&amp;ColVar.item(0).SubItems\"> anidado.",
                ApplicableClasses=new List<string>{ "Grid", "GridRow", "GridColumn" },
                Example="<grid controlName=\"G\" collection=\"&amp;Items\"><table controlName=\"GT\" tableType=\"Responsive\"><row><cell><data attribute=\"&amp;Items\" fieldSpecifier=\"item(0).title\" labelPosition=\"None\" /></cell></row></table></grid>" },
            new ControlInfo { Name="SimpleGrid", FormElement="<simplegrid>", Confirmed=true, Source="dump home + EmpresaWW",
                KeyAttributes="controlName; columnas = <item attribute=\"Att\" [titleExp=\"..\"] [class=\"..\"] /> (tabular simple).",
                ApplicableClasses=new List<string>{ "Grid", "GridColumn" },
                Example="<simplegrid controlName=\"Grid2\"><item attribute=\"c\" /><item attribute=\"b\" /></simplegrid>" },
            new ControlInfo { Name="Group", FormElement="<group>", Confirmed=true, Source="dump home",
                KeyAttributes="controlName, caption; contenedor con título. Adentro un <table>.",
                ApplicableClasses=new List<string>{ "Group" },
                Example="<group controlName=\"Group1\"><table controlName=\"GT\" tableType=\"Responsive\"><row><cell>...</cell></row></table></group>" },
            new ControlInfo { Name="Image", FormElement="<image>", Confirmed=true, Source="dump home",
                KeyAttributes="controlName, image=\"<guid>-<Modulo>.<nombre>\" (referencia a un objeto Image de la KB), class.",
                ApplicableClasses=new List<string>{ "Image" },
                Example="<image controlName=\"Image1\" image=\"9fb193d9-...-GeneXusUnanimo.upload_ico_light\" />" },
            new ControlInfo { Name="Hyperlink", FormElement="<hyperlink>", Confirmed=true, Source="dump home",
                KeyAttributes="text, class; href vía PATTERN_ELEMENT_CUSTOM_PROPERTIES (Name=href, Value=url).",
                ApplicableClasses=new List<string>{ },
                Example="<hyperlink text=\"Google\" PATTERN_ELEMENT_CUSTOM_PROPERTIES=\"&lt;Properties&gt;&lt;Property&gt;&lt;Name&gt;href&lt;/Name&gt;&lt;Value&gt;www.google.cl&lt;/Value&gt;&lt;/Property&gt;&lt;/Properties&gt;\" />" },
            new ControlInfo { Name="EmbeddedPage", FormElement="<embeddedpage>", Confirmed=true, Source="dump home",
                KeyAttributes="controlName (embebe otra página).", ApplicableClasses=new List<string>{ },
                Example="<embeddedpage controlName=\"EmbPage1\" />" },
            new ControlInfo { Name="HorizontalRule", FormElement="<horizontalrule>", Confirmed=true, Source="dump home",
                KeyAttributes="(separador; sin controlName).", ApplicableClasses=new List<string>{ },
                Example="<horizontalrule />" },
            new ControlInfo { Name="ContentPlaceHolder", FormElement="<contentholder>", Confirmed=true, Source="GxBrain_MP.xpz (master real)",
                KeyAttributes="controlName. Placeholder OBLIGATORIO de una MasterPage: ahí se renderizan las content pages.",
                ApplicableClasses=new List<string>{ },
                Example="<contentholder controlName=\"ContentHolder\" />" },
        };
    }
}
