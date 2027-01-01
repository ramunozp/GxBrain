using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Genexus.Common.CustomTypes;
using Artech.Genexus.Common.Parts;
using Artech.Genexus.Common.Types;
using Newtonsoft.Json;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>
    /// TOOL INTERNA (oculta al LLM, ver InternalToolNames): copia fielmente las variables de un objeto
    /// real a un temporal de validación (GxBTmp_*). Usa los mecanismos del propio SDK:
    ///  - Variable.Clone(VariablesPart): serializa/deserializa la variable completa (XML del SDK), así que
    ///    conserva tipo base, longitud, decimales, signo, colección, basada en atributo/dominio, SDT con
    ///    módulo, External Object, tipos de usuario/extendidos, LONGVARCHAR/CHARACTER, etc.
    ///  - Respaldo por variable: Variable.MoveToPart (new Variable + CopyPropertiesFrom + Add).
    /// </summary>
    public class CopyVariablesTool : KbToolBase
    {
        public override string Name => InternalToolNames.CopyVariables;
        public override bool IsReadOnly => false;
        public override bool RequiresDiffApproval => false;

        public override string Description =>
            "INTERNA. Copia todas las variables no implícitas de un objeto a un objeto temporal GxBTmp_* " +
            "preservando el tipo completo (SDT, colección, External Object, tipos de usuario).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("sourceObjectName", "string", "Objeto origen"),
            Optional("sourceObjectType", "string", "Tipo del objeto origen", null),
            Required("targetObjectName", "string", "Objeto destino. DEBE empezar con GxBTmp_"),
            Optional("targetObjectType", "string", "Tipo del objeto destino", null),
            Optional("typeMap", "string", "JSON {objeto real: temporal}: las variables de esos tipos pasan al temporal", null)
        );

        public override string RequiredPart => GxPart.Variables;
        public override IReadOnlyList<string> ApplicableTypes => KbObjectPartRegistry.TypesWithVariables;

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> parameters)
        {
            string srcName = GetString(parameters, "sourceObjectName");
            string srcType = GetString(parameters, "sourceObjectType");
            string dstName = GetString(parameters, "targetObjectName");
            string dstType = GetString(parameters, "targetObjectType");

            if (!TempObjectNameGuard.IsTempName(dstName))
                return ToolResult.Fail($"copy_variables solo acepta destinos temporales con prefijo '{TempObjectNameGuard.Prefix}'. Recibido: '{dstName}'.");

            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var src = GetLiveKbObject(model, srcName, srcType);
                if (src == null) return ToolResult.Fail($"Objeto origen '{srcName}' no encontrado en la KB.");
                var dst = FindObject(model, dstName, dstType);
                if (dst == null) return ToolResult.Fail($"Objeto destino '{dstName}' no encontrado en la KB.");

                var srcVp = src.Parts.Get<VariablesPart>();
                var dstVp = dst.Parts.Get<VariablesPart>();
                if (srcVp == null) return ToolResult.Fail($"'{srcName}' no tiene VariablesPart.");
                if (dstVp == null) return ToolResult.Fail($"'{dstName}' no tiene VariablesPart.");

                var typeMapJson = GetString(parameters, "typeMap");
                var typeMap = string.IsNullOrWhiteSpace(typeMapJson)
                    ? new Dictionary<string, string>()
                    : new Dictionary<string, string>(
                        JsonConvert.DeserializeObject<Dictionary<string, string>>(typeMapJson), StringComparer.OrdinalIgnoreCase);

                var copied = new List<string>();
                var notCopied = new List<object>();

                int srcCountBefore = srcVp.Variables.Cast<Variable>().Count();
                int dstCountBefore = dstVp.Variables.Cast<Variable>().Count();
                Log.Info($"[copy_variables] INICIO temporal='{dstName}' largo={dstName.Length} objetoReal='{srcName}' variablesOrigen={srcCountBefore} variablesDestinoAntes={dstCountBefore}");

                // ToList(): la colección del SDK es viva y puede mutar durante la enumeración.
                foreach (var v in srcVp.Variables.Cast<Variable>().ToList())
                {
                    string vn = v.Name;
                    if (string.IsNullOrWhiteSpace(vn)) continue;
                    if (v.IsStandard) continue;   // implícitas/estándar: el temporal ya las tiene

                    if (dstVp.Variables.Cast<Variable>().ToList().Any(x =>
                            string.Equals(x.Name, vn, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (dstVp.GetVariable(vn)?.IsStandard == true) continue;
                        notCopied.Add(new { name = vn, reason = "ya existe en el destino" });
                        continue;
                    }

                    try
                    {
                        var clone = v.Clone(dstVp);
                        // Las variables auto-definidas (idIsAutoDefinedVariable=True) que el source no
                        // referencia las borra GeneXus al guardar; el temporal se guarda SIN source en
                        // este punto, así que se perdían (reproducido: &causas_fechaAnomalia, 45→44).
                        // Solo afecta al temporal; el objeto real no se toca.
                        ClearAutoDefined(clone, vn);
                        RelinkType(model, v, clone, typeMap);
                        dstVp.Add(clone);
                        copied.Add(vn);
                        LogXmlComparison(vn, v, clone);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"copy_variables: Clone de '&{vn}' falló ({ex.Message}); se intenta MoveToPart.");
                        try
                        {
                            // Si Clone dejó algo a medias en el destino, no seguir: MoveToPart reutiliza por nombre.
                            v.MoveToPart(dstVp, out _);
                            ClearAutoDefined(dstVp.GetVariable(vn), vn);   // ver comentario en Clone
                            RelinkType(model, v, dstVp.GetVariable(vn), typeMap);
                            copied.Add(vn);
                        }
                        catch (Exception ex2)
                        {
                            Log.Warn($"copy_variables: no se pudo copiar '&{vn}' ({v.Type}): {ex2.Message}");
                            notCopied.Add(new { name = vn, reason = ex2.Message });
                        }
                    }
                }

                if (copied.Count > 0) dst.Save();   // un solo Save() al final
                dstVp = Reread(model, dst).Parts.Get<VariablesPart>() ?? dstVp;

                var lostAfterSave = new List<string>();
                int dstCountAfter = dstVp.Variables.Cast<Variable>().Count();
                Log.Info($"[copy_variables] FIN temporal='{dstName}' variablesOrigen={srcCountBefore} variablesDestinoAntes={dstCountBefore} variablesDestinoDespuesDelSave={dstCountAfter}");
                foreach (var cn in copied)
                {
                    try
                    {
                        var d = dstVp.GetVariable(cn);
                        if (d == null)
                        {
                            Log.Warn($"[copy_variables] POST-SAVE &{cn}: no encontrada en el destino después del Save.");
                            notCopied.Add(new { name = cn, reason = "GeneXus la quitó del destino al guardar" });
                            lostAfterSave.Add(cn);
                            continue;
                        }
                        var expected = VariableReadBack.From(srcVp.Variables.Cast<Variable>().ToList()
                            .First(x => string.Equals(x.Name, cn, StringComparison.OrdinalIgnoreCase)));
                        expected.Description = null; // no afecta la validación del temporal
                        var diff = expected.Mismatch(VariableReadBack.From(d));
                        if (diff != null)
                        {
                            Log.Warn($"[copy_variables] POST-SAVE &{cn}: quedó distinta al origen: {diff}");
                            notCopied.Add(new { name = cn, reason = diff });
                            lostAfterSave.Add(cn);
                        }
                        Log.Info($"[copy_variables] POST-SAVE &{d.Name}: tipo={d.Type} longitud={d.Length} decimales={d.Decimals} coleccion={d.IsCollection} atributoBase='{d.AttributeBasedOn?.Name}' dominioBase='{d.DomainBasedOn?.Name}'");
                    }
                    catch (Exception exLog)
                    {
                        Log.Warn($"[copy_variables] POST-SAVE &{cn}: no se pudo leer en el destino: {exLog.Message}");
                    }
                }

                foreach (var lost in lostAfterSave) copied.Remove(lost);
                Log.Info($"copy_variables '{srcName}' → '{dstName}': {copied.Count} copiadas, {notCopied.Count} no copiadas.");
                return ToolResult.Ok(new
                {
                    copiedCount = copied.Count,
                    copied,
                    notCopied,
                    sourceObjectName = srcName,
                    targetObjectName = dstName
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en copy_variables '{srcName}' → '{dstName}'.", ex);
                return ToolResult.Fail(BuildSaveError($"copiar variables de '{srcName}' a '{dstName}'", ex));
            }
        }

        // Si el tipo de la variable es un objeto de 'typeMap' (Business Component, SDT o su ítem), enlaza la
        // copia con el temporal conservando ítem y colección. Si no enlaza, queda apuntando al real.
        private void RelinkType(KBModel model, Variable origin, Variable copy, Dictionary<string, string> typeMap)
        {
            if (copy == null || typeMap.Count == 0) return;
            try
            {
                var type = origin.GetPropertyValue<AttCustomType>("ATTCUSTOMTYPE");
                if (type == null || string.IsNullOrEmpty(type.Guid)) return;
                var key = AttCustomType.GetEntityKey(model, type);
                var target = key == null ? null : KBObject.Get(model, key);
                if (target == null || !typeMap.TryGetValue(target.Name, out var temp)) return;

                // Descripción: 'Objeto', 'Objeto.Item' o con módulo delante o detrás.
                var path = (type.GetDescription(model) ?? string.Empty).Split(',')[0].Trim().Split('.');
                int at = Array.FindIndex(path, s => string.Equals(s, target.Name, StringComparison.OrdinalIgnoreCase));
                var text = at < 0 ? temp : string.Join(".", new[] { temp }.Concat(path.Skip(at + 1)));
                bool isCollection = origin.IsCollection;
                if (!DataType.ParseInto(model, text, copy))
                    Log.Warn($"[copy_variables] &{origin.Name}: '{text}' no enlazó; queda el tipo original.");
                copy.IsCollection = isCollection;
            }
            catch (Exception ex)
            {
                Log.Warn($"[copy_variables] &{origin.Name}: no se pudo enlazar con el temporal: {ex.Message}");
            }
        }

        // Marca la variable copiada como NO auto-definida, para que GeneXus no la quite al guardar el
        // temporal sin source. Si falla, se loguea y la copia sigue (el POST-SAVE detecta la pérdida).
        private void ClearAutoDefined(Variable v, string vn)
        {
            if (v == null) return;
            try { v.SetPropertyValue("idIsAutoDefinedVariable", false); }
            catch (Exception ex) { Log.Warn($"[copy_variables] &{vn}: no se pudo desmarcar idIsAutoDefinedVariable: {ex.Message}"); }
        }

        // Normaliza el XML de una variable quitando lo que naturalmente difiere (Id / Guid).
        private static string NormalizeVariableXml(string xml)
        {
            var doc = XDocument.Parse(xml);
            doc.Descendants().Attributes()
                .Where(a => string.Equals(a.Name.LocalName, "Id", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(a.Name.LocalName, "Guid", StringComparison.OrdinalIgnoreCase))
                .ToList().ForEach(a => a.Remove());
            doc.Descendants()
                .Where(e => string.Equals(e.Name.LocalName, "Id", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(e.Name.LocalName, "Guid", StringComparison.OrdinalIgnoreCase))
                .ToList().ForEach(e => e.Remove());
            // Formato <Property><Name>Id</Name><Value>..</Value></Property>. También se ignoran
            // IsStandardVariable (la agrega Clone) e idIsAutoDefinedVariable (se fuerza a False a propósito).
            doc.Descendants()
                .Where(e => e.Elements().Any(c => string.Equals(c.Name.LocalName, "Name", StringComparison.OrdinalIgnoreCase)
                         && (string.Equals(c.Value, "Id", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(c.Value, "Guid", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(c.Value, "IsStandardVariable", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(c.Value, "idIsAutoDefinedVariable", StringComparison.OrdinalIgnoreCase))))
                .ToList().ForEach(e => e.Remove());
            return doc.ToString(SaveOptions.DisableFormatting);
        }

        private void LogXmlComparison(string vn, Variable origin, Variable clone)
        {
            try
            {
                string xo = origin.SerializeToXml();
                string xd = clone.SerializeToXml();
                string no, nd;
                try { no = NormalizeVariableXml(xo); nd = NormalizeVariableXml(xd); }
                catch (Exception exN)
                {
                    Log.Warn($"[copy_variables] &{vn}: no se pudo normalizar el XML ({exN.Message}); se compara el XML crudo.");
                    no = xo; nd = xd;
                }
                if (string.Equals(no, nd, StringComparison.Ordinal))
                    Log.Info($"[copy_variables] &{vn}: idéntica");
                else
                    Log.Info($"[copy_variables] &{vn}: DIFIERE" + Environment.NewLine + "ORIGEN: " + xo + Environment.NewLine + "DESTINO: " + xd);
            }
            catch (Exception ex)
            {
                Log.Warn($"[copy_variables] &{vn}: no se pudo comparar el XML origen/destino: {ex.Message}");
            }
        }
    }
}
