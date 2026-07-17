using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Models;
using GxBrain.Logging;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Plugin
{
    internal class NavigationHandler
    {
        private static readonly GxLogger Log = GxLogger.For<NavigationHandler>();

        private static readonly Regex _navPattern = new Regex(
            @"^\s*(?:" +
                @"abre?|abrir|abrí|abrís|open|" +
                @"navega(?:r)?|ve\s+a|ir\s+a|go\s+to|navigate(?:\s+to)?|dirí?gete\s+a|llevarme\s+a|ll[eé]vame\s+a|" +
                @"mu[eé]str[ae]me?|mostrar?|show(?:\s+me)?|display|visualiza(?:r)?|ense[ñn][aá]me?|" +
                @"accede(?:r)?|entra(?:r)?\s+a|access|" +
                @"ver?|view|mira(?:r)?|look\s+at|" +
                @"jump\s+to|switch\s+to|take\s+me\s+to|ir\s+al?" +
            @")\s+" +
            @"(?:(?:el|la|al|a|the|un|una|los|las)\s+)?" +
            @"(?:objeto|object|transacci[oó]n|transaction|procedure|procedimiento|" +
                @"webpanel|panel|workpanel|sdt|dominio|domain|m[oó]dulo|module|" +
                @"reporte|report|dataprovider|query|tabla|table)?\s*" +
            @"['""]?(\w+)['""]?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly SessionContext _session;
        private readonly int _sessionTokensIn;
        private readonly int _sessionTokensOut;
        private readonly decimal _sessionCostUsd;

        public NavigationHandler(SessionContext session, int tokensIn, int tokensOut, decimal costUsd)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _sessionTokensIn = tokensIn;
            _sessionTokensOut = tokensOut;
            _sessionCostUsd = costUsd;
        }

        public string TryHandleNavigation(string prompt)
        {
            var match = _navPattern.Match(prompt.Trim());
            if (!match.Success) return null;

            var objectName = match.Groups[1].Value.Trim();
            if (string.IsNullOrWhiteSpace(objectName)) return null;

            Log.Info($"[NavigationHandler] Intento de apertura: '{objectName}'.");

            try
            {
                var model = UIServices.KB?.CurrentKB?.DesignModel;
                if (model == null) return null;

                var obj = model.Objects.GetAll()
                    .FirstOrDefault(o =>
                        string.Equals(o.Name, objectName, StringComparison.OrdinalIgnoreCase));

                if (obj == null)
                {
                    var typeDesc = Artech.Architecture.Common.Descriptors.KBObjectDescriptor.Get(objectName);
                    if (typeDesc != null)
                    {
                        var ofType = model.Objects.GetAll()
                            .Where(o => o.Type == typeDesc.Id).ToList();
                        if (ofType.Count == 1)
                        {
                            obj = ofType[0];
                        }
                        else if (ofType.Count > 1)
                        {
                            var names = string.Join(", ", ofType.Take(10).Select(o => o.Name));
                            Log.Info($"[NavigationHandler] Tipo '{typeDesc.Name}': {ofType.Count} objetos — listando.");
                            return JsonConvert.SerializeObject(new
                            {
                                explanation = $"Hay {ofType.Count} objeto(s) de tipo {typeDesc.Name}: {names}. Indicá cuál abrimos.",
                                actionsJson = (string)null,
                                tokensIn = _sessionTokensIn,
                                tokensOut = _sessionTokensOut,
                                costUsd = (double)_sessionCostUsd
                            });
                        }
                    }
                }

                if (obj == null)
                {
                    var candidates = model.Objects.GetAll()
                        .Where(o => o.Name.IndexOf(objectName, StringComparison.OrdinalIgnoreCase) >= 0)
                        .ToList();
                    if (candidates.Count == 1)
                    {
                        obj = candidates[0];
                    }
                    else if (candidates.Count > 1)
                    {
                        var names = string.Join(", ", candidates.Take(10).Select(o => o.Name));
                        Log.Info($"[NavigationHandler] '{objectName}' parcial: {candidates.Count} candidatos — listando.");
                        return JsonConvert.SerializeObject(new
                        {
                            explanation = $"Encontré {candidates.Count} objeto(s) con '{objectName}' en el nombre: {names}. ¿Cuál abrimos?",
                            actionsJson = (string)null,
                            tokensIn = _sessionTokensIn,
                            tokensOut = _sessionTokensOut,
                            costUsd = (double)_sessionCostUsd
                        });
                    }
                }

                if (obj == null)
                {
                    Log.Info($"[NavigationHandler] '{objectName}' no encontrado — derivando a LLM.");
                    return null;
                }

                var opened = false;
                try
                {
                    var docMgr = UIServices.DocumentManager;
                    if (docMgr != null) { docMgr.OpenDocument(obj, new OpenDocumentOptions()); opened = true; }
                }
                catch (Exception exOpen)
                {
                    Log.Warn($"[NavigationHandler] DocumentManager.OpenDocument falló: {exOpen.Message}");
                    try
                    {
                        var objsSvc = UIServices.Objects;
                        if (objsSvc != null) { objsSvc.Open(obj, new OpenDocumentOptions()); opened = true; }
                    }
                    catch (Exception exOpen2) { Log.Warn($"[NavigationHandler] Objects.Open falló: {exOpen2.Message}"); }
                }

                var typeName = obj.TypeDescriptor?.Name ?? "Objeto";
                var msg = opened
                    ? $"'{obj.Name}' ({typeName}) abierto en el editor."
                    : $"'{obj.Name}' ({typeName}) encontrado pero no se pudo abrir en el editor.";

                Log.Info($"[NavigationHandler] {msg}");
                return JsonConvert.SerializeObject(new
                {
                    explanation = msg,
                    actionsJson = (string)null,
                    tokensIn = _sessionTokensIn,
                    tokensOut = _sessionTokensOut,
                    costUsd = (double)_sessionCostUsd
                });
            }
            catch (Exception ex)
            {
                Log.Warn($"[NavigationHandler] Error: {ex.Message}");
                return null;
            }
        }
    }
}