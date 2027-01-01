using System;
using System.Collections.Generic;

namespace GxBrain.Core.Validation
{
    /// <summary>
    /// Palabras, funciones y métodos propios de GeneXus 16/18. La lista NO es exhaustiva y nunca decide un
    /// bloqueo: solo evita consultar la KB (y emitir avisos) por nombres que seguro no son objetos.
    /// </summary>
    public static class GeneXusBuiltins
    {
        private static readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // estructuras de control y navegación
            "if","else","elseif","endif","do","while","enddo","for","endfor","each","endeach","in","to","step","exit",
            "case","endcase","otherwise","using","new","endnew","when","duplicate","delete","update","insert",
            "commit","rollback","return","print","call","udp","submit","link","popup","sub","endsub","event","endevent",
            "xfor","xnew","xdelete","eject","footer","header","lineno","noskip","compound","wait","composite","endcomposite",
            // reglas declarativas
            "parm","pare","error","msg","warning","noaccept","accept","default","serial","add","subtract","prompt",
            "noprompt","refcall","refmsg","equal","error_handler","color","assignment","noread","allownull","hidden",
            "output_file","printer","nopromptrule","defaultmode","nocheck","readrules",
            // eventos y triggers
            "start","refresh","load","enter","after","before","afterinsert","afterupdate","afterdelete",
            "aftercomplete","aftervalidate","afterlevel","beforeinsert","beforeupdate","beforedelete",
            "beforecomplete","beforevalidate","trackcontext","onmessage","isvalid",
            // numéricas y agregados
            "abs","int","round","roundtoeven","trunc","truncate","mod","frac","random","rseed","rand","sqrt","exp","ln","log",
            "power","max","min","sum","count","average","find","val",
            // texto y conversión
            "len","length","substr","substring","trim","ltrim","rtrim","str","chr","asc","concat","upper","lower",
            "toupper","tolower","padl","padr","padleft","padright","space","newline","strreplace","replace",
            "replaceregex","ismatch","matches","split","splitregex","join","strsearch","strsearchrev","indexof",
            "lastindexof","startswith","endswith","contains","charat","reverse","left","right","format",
            "tostring","toformattedstring","tonumeric","toboolean","fromstring","tojson","fromjson","toxml","fromxml",
            "fromimage","fromurl","formatdatetime","gxmleencode","urlencode","urldecode","htmlencode","htmldecode",
            // fecha y hora
            "now","today","yesterday","tomorrow","date","datetime","time","year","month","day","hour","minute","second",
            "millisecond","dow","cdow","cmonth","age","eom","addyr","addmth","dtoc","ctod","ttoc","ctot","tsec","tdiff",
            "ymdtod","dtoymd","ymdtot","ymdhmstot","ymdhmsmtot","ttod","dtot","servernow","serverdate","servertime",
            "adddays","addmonths","addyears","addhours","addminutes","addseconds","difference","todate",
            "todatetime","resettime","isempty",
            // sistema
            "userid","userlogin","usercls","pgmname","pgmdesc","sleep","readregistry","writeregistry","getlocation",
            "setfocus","getcontext","getmessagetext","getlanguage","setlanguage","confirm","dbmsversion",
            "databasename","wsid","encrypt64","decrypt64","encrypt","decrypt","getencryptionkey","getsitekey",
            "checksum","checksumbase64","getsmtperrortext","gxgetmobiledevice","getcookie","setcookie",
            // nulos, lógica y métodos de tipos
            "iif","empty","setempty","nullvalue","isnull","isnotnull","setnull","isnulloremply","isnullorempty",
            "getoldvalue","oldvalue","old","enabled","visible","clear","clone","sort","item","add","remove",
            "current","getvalidationresult","getmessages","success","fail","getdescription","convert","getvalues",
            // tipos de dato
            "numeric","character","varchar","boolean","longvarchar","blob","image","audio","video","geopoint",
            "geography","guid","blobfile",
            // literales, operadores y cláusulas de For Each
            "true","false","null","not","and","or","xor","like","out","input","output","inout",
            "where","order","none","defined","by","unique","skip","blocking","distinct","inner","outer",
            "on","having","group","into","exists","selector"
        };

        public static bool IsKnown(string name) => Names.Contains(name);
    }
}
