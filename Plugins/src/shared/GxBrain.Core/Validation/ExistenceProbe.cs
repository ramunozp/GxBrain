using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using Newtonsoft.Json.Linq;

namespace GxBrain.Core.Validation
{
    /// <summary>Resultado tri-estado de una consulta de existencia.</summary>
    public enum Existence
    {
        Exists,
        NotExists,
        /// <summary>La consulta falló o devolvió datos no interpretables: no se sabe.</summary>
        Unknown
    }

    public struct ExistenceResult
    {
        public Existence State;
        /// <summary>Motivo cuando State == Unknown (error de la tool, dato nulo, excepción).</summary>
        public string Reason;

        public static ExistenceResult Of(Existence s, string reason = null)
            => new ExistenceResult { State = s, Reason = reason };
    }

    /// <summary>
    /// Consulta "check_object_exists" distinguiendo "no existe" de "no se pudo verificar".
    /// Sin estado: todo llega por parámetro. No hay log en Core: el motivo viaja en el resultado.
    /// </summary>
    public static class ExistenceProbe
    {
        public static ExistenceResult ObjectExists(IGxToolsWrapper tools, SessionContext session, string name,
            string objectType = null)
        {
            try
            {
                var args = new Dictionary<string, object> { { "objectName", name } };
                if (!string.IsNullOrWhiteSpace(objectType)) args["objectType"] = objectType;
                var r = tools.Invoke("check_object_exists", args, session);
                if (r == null)
                    return ExistenceResult.Of(Existence.Unknown, "la tool no devolvió resultado");
                if (!r.Success)
                    return ExistenceResult.Of(Existence.Unknown, "la tool falló: " + (r.Error ?? "sin detalle"));
                if (r.Data == null)
                    return ExistenceResult.Of(Existence.Unknown, "la tool no devolvió datos");

                var jo = JObject.FromObject(r.Data);
                var token = jo["exists"];
                if (token == null || token.Type != JTokenType.Boolean)
                    return ExistenceResult.Of(Existence.Unknown, "la respuesta no incluye el campo booleano 'exists'");
                return ExistenceResult.Of(token.Value<bool>() ? Existence.Exists : Existence.NotExists);
            }
            catch (Exception ex)
            {
                return ExistenceResult.Of(Existence.Unknown, "excepción: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // Existe como atributo/objeto con ese nombre, o como PK implícita ("XxxId" de la transacción "Xxx").
        // Una sola consulta por nombre (antes se repetía la misma consulta dos veces).
        public static ExistenceResult AttributeOrIdExists(IGxToolsWrapper tools, SessionContext session, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return ExistenceResult.Of(Existence.NotExists);

            var direct = ObjectExists(tools, session, name);
            if (direct.State == Existence.Exists) return direct;

            ExistenceResult? pk = null;
            if (name.EndsWith("Id", StringComparison.OrdinalIgnoreCase) && name.Length > 2)
            {
                var r = ObjectExists(tools, session, name.Substring(0, name.Length - 2));
                if (r.State == Existence.Exists) return r;
                pk = r;
            }

            if (direct.State == Existence.Unknown) return direct;
            if (pk.HasValue && pk.Value.State == Existence.Unknown) return pk.Value;
            return ExistenceResult.Of(Existence.NotExists);
        }
    }
}
