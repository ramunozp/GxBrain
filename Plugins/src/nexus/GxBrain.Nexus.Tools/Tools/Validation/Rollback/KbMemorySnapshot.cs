using System;
using System.Collections;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Artech.Architecture.Common.Objects;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>
    /// Memorias que ni Rollback ni ResetCaches limpian (informe X3): tipos de ítem de SDT, bibliotecas CSS,
    /// definiciones de User Control, partes de los modelos y el hilo de cambios remotos.
    /// </summary>
    public static class KbMemorySnapshot
    {
        public const string Section = "memorias";
        private const string Services = "Artech.Genexus.Common.Services.GenexusBLServices";
        private const string Libraries = "Artech.Packages.Genexus.BL.Services.BaseLibraryManagerService";
        private static readonly GxLogger Log = GxLogger.For(typeof(KbMemorySnapshot));

        public static void Read(KnowledgeBase kb, KbSnapshot snapshot)
        {
            snapshot.Section(Section);
            Try(snapshot, "tipos de ítem de SDT", () => MemoryDigest.AddDictionary(snapshot, Section, "SDTItemTypes",
                MemoryDigest.StaticMember(FindType("Artech.Genexus.Common.Types.SDTLevelTypeInfo"), "SDTItemTypes")));
            Try(snapshot, "bibliotecas CSS", () => BaseLibraries(kb, snapshot));
            Try(snapshot, "definiciones de User Control", () => MemoryDigest.AddDictionary(snapshot, Section, "UserControls",
                MemoryDigest.Member(Service("UserControlsManager"), "m_KbControlsDefinitions")));
            Try(snapshot, "partes del modelo de diseño", () => ModelParts(snapshot, "diseño", kb.DesignModel));
            Try(snapshot, "partes del modelo destino", () => ModelParts(snapshot, "destino", kb.DesignModel.Environment.TargetModel));
            Try(snapshot, "hilo de cambios remotos", () => snapshot.Add(Section, "hilo-cambios-remotos", RemoteThread(kb)));
        }

        /// <summary>Lo mismo que hace GeneXus en AfterRollback. Lanza si no lo encuentra.</summary>
        public static void ClearNormalizationCaches()
        {
            var service = Service("Normalization");
            var clear = service.GetType().GetMethod("ClearAllCaches", Type.EmptyTypes)
                        ?? throw new MissingMemberException(service.GetType().FullName, "ClearAllCaches");
            clear.Invoke(service, null);
        }

        private static object Service(string name)
            => MemoryDigest.StaticMember(FindType(Services), name)
               ?? throw new InvalidOperationException($"{Services}.{name} es null.");

        private static Type FindType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName, false);
                if (type != null) return type;
            }
            throw new TypeLoadException("No se encontró el tipo " + fullName);
        }

        private static void BaseLibraries(KnowledgeBase kb, KbSnapshot snapshot)
        {
            var type = FindType(Libraries);
#if GX16
            MemoryDigest.AddDictionary(snapshot, Section, "css", MemoryDigest.StaticMember(type, "sBaseStyles"));
#else
            MemoryDigest.AddDictionary(snapshot, Section, "css-instalación",
                MemoryDigest.StaticMember(type, "s_InstallationBaseLibraries"));
            MemoryDigest.AddDictionary(snapshot, Section, "css-versión", LibraryCache(type, "GetVersionLibraries", kb.DesignModel));
            MemoryDigest.AddDictionary(snapshot, Section, "css-kb", LibraryCache(type, "GetKnowledgeBaseLibraries", kb));
#endif
        }

#if !GX16
        private static object LibraryCache(Type type, string method, object argument)
        {
            var get = type.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                      ?? throw new MissingMemberException(type.FullName, method);
            return get.Invoke(null, new[] { argument });
        }
#endif

        private static void ModelParts(KbSnapshot snapshot, string label, KBModel model)
        {
            foreach (KBModelPart part in model.Parts)
                using (var writer = new StringWriter())
                using (var sha = SHA1.Create())
                {
                    part.Serialize(writer);
                    snapshot.Add(Section, $"modelo-{label} parte {part.Type}",
                        BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(writer.ToString()))).Replace("-", ""));
                }
        }

        // El campo del hilo tiene otro nombre (ofuscado) en GX18: se busca por tipo.
        private static string RemoteThread(KnowledgeBase kb)
        {
            var agent = MemoryDigest.Member(kb, "RemoteAgent");
            if (agent == null) return "sin agente";
            var field = agent.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                            .FirstOrDefault(f => f.FieldType == typeof(BackgroundWorker))
                        ?? throw new MissingMemberException(agent.GetType().FullName, "BackgroundWorker");
            var worker = (BackgroundWorker)field.GetValue(agent);
            return worker == null ? "sin hilo" : worker.IsBusy ? "vivo" : "detenido";
        }

        private static void Try(KbSnapshot snapshot, string what, Action read)
        {
            try { read(); }
            catch (Exception ex)
            {
                Log.Warn($"[probe_rollback] No se pudo leer {what}: {ex.Message}");
                snapshot.Failures.Add($"Memorias: no se pudo leer {what}: {ex.Message}");
            }
        }
    }
}
