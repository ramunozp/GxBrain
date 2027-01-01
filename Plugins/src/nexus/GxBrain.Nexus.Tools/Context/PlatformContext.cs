using System;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Services;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Entities;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Context
{
    /// <summary>
    /// Lee la plataforma de la KB activa (generador principal y secundarios) desde el GxModel del SDK.
    /// GX16: GxModel.Environment / Environments. GX18: GxModel.Generator / Generators.
    /// </summary>
    public static class PlatformContext
    {
        private static readonly GxLogger StaticLog = GxLogger.For(typeof(PlatformContext));

        /// <summary>Perfil del modelo dado, o null si no se puede leer el GxModel.</summary>
        public static PlatformProfile Read(KBModel model)
        {
            if (model == null) return null;
            try
            {
                var gx = model.GetAs<GxModel>();
                if (gx == null) return null;
#if GX16
                var primary = gx.Environment?.GeneratorType;
                var all = gx.Environments?.Select(e => e.GeneratorType) ?? Enumerable.Empty<GeneratorType>();
#else
                var primary = gx.Generator?.GeneratorType;
                var all = gx.Generators?.Select(g => g.GeneratorType) ?? Enumerable.Empty<GeneratorType>();
#endif
                var kinds = all.Select(Classify).ToList();
                if (!primary.HasValue)
                    return kinds.Count == 0 ? null : new PlatformProfile(kinds[0], kinds);
                return new PlatformProfile(Classify(primary.Value), kinds);
            }
            catch (Exception ex)
            {
                StaticLog.Warn("[PlatformContext] No se pudo leer la plataforma de la KB: " + ex.Message);
                return null;
            }
        }

        /// <summary>Perfil de la KB activa (null si no hay KB abierta o no se puede leer).</summary>
        public static PlatformProfile ReadCurrentKb()
        {
            try
            {
                return Read(UIServices.KB?.CurrentKB?.DesignModel);
            }
            catch (Exception ex)
            {
                StaticLog.Warn("[PlatformContext] Sin KB activa para leer la plataforma: " + ex.Message);
                return null;
            }
        }

        /// <summary>Línea de contexto para Claude de la KB activa, o null si no hay perfil.</summary>
        public static string DescribeCurrentKb() => PanelTypeResolver.Describe(ReadCurrentKb());

        /// <summary>Familia de un generador GeneXus (los valores vienen del enum del SDK, igual en GX16 y GX18).</summary>
        internal static PlatformKind Classify(GeneratorType type)
        {
            switch (type)
            {
                case GeneratorType.CSharpWeb:
                case GeneratorType.JavaWeb:
                case GeneratorType.RubyWeb:
                case GeneratorType.NetCore:
                    return PlatformKind.Web;
                case GeneratorType.CSharpWin:
                case GeneratorType.JavaWin:
                    return PlatformKind.Win;
                case GeneratorType.SmartDevices:
                case GeneratorType.Android:
                case GeneratorType.ObjectiveC:
                case GeneratorType.Swift:
                    return PlatformKind.SmartDevices;
                default:
                    return PlatformKind.Other;
            }
        }
    }
}
