using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Connect
{
    class Program
    {
        private const string GxBrainMcpName = "gxbrain";

        static int Main(string[] args)
        {
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* consola redirigida */ }

            if (args.Length > 0)
            {
                var cmd = args[0].ToLowerInvariant();
                if (cmd == "--help" || cmd == "-h" || cmd == "help") { ShowHelp(); return 0; }
                if (cmd == "disconnect") return Disconnect(Environment.CurrentDirectory) ? 0 : 1;
            }

            return Connect(Environment.CurrentDirectory) ? 0 : 1;
        }

        static bool Connect(string dir)
        {
            var port = ResolvePort(dir);
            if (string.IsNullOrEmpty(port))
            {
                RenderHeader();
                Console.WriteLine();
                Console.WriteLine("  No se detectó el MCP de GxBrain en esta carpeta.");
                Console.WriteLine("  Abre la terminal en la carpeta web/GxBrain de la KB");
                Console.WriteLine("  y verifica que GeneXus esté abierto con GxBrain activo.");
                Console.WriteLine();
                return false;
            }

            try
            {
                WriteLocalConfig(dir, port);
            }
            catch (Exception ex)
            {
                RenderHeader();
                Console.WriteLine();
                Console.WriteLine($"  Error al escribir opencode.json local: {ex.Message}");
                Console.WriteLine();
                return false;
            }

            RenderHeader();
            Console.WriteLine();
            Console.WriteLine($"  Puerto {port}  ·  {GetKbName(dir)}");
            Console.WriteLine("  ✓ Conectado");
            Console.WriteLine();
            Console.WriteLine("  Ya puedes ejecutar: opencode");
            Console.WriteLine();
            return true;
        }

        static bool Disconnect(string dir)
        {
            RenderHeader();
            Console.WriteLine();
            try
            {
                var existed = RemoveLocalEntry(dir);
                if (!existed)
                    Console.WriteLine("  No hay opencode.json local en esta carpeta.");
                else
                    Console.WriteLine("  ✓ Desconectado (entrada gxbrain removida del opencode.json local).");
                Console.WriteLine();
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  Error: {ex.Message}");
                Console.WriteLine();
                return false;
            }
        }

        // Lee mcp_port.txt del directorio actual. Devuelve null si no existe o está vacío.
        static string ResolvePort(string dir)
        {
            var portFile = Path.Combine(dir, "mcp_port.txt");
            if (File.Exists(portFile))
            {
                var p = File.ReadAllText(portFile).Trim();
                if (!string.IsNullOrEmpty(p)) return p;
            }
            return null;
        }

        // Crea o actualiza opencode.json local conservando el resto del contenido.
        static void WriteLocalConfig(string dir, string port)
        {
            var path = Path.Combine(dir, "opencode.json");
            JObject config;
            if (File.Exists(path))
            {
                var content = File.ReadAllText(path);
                config = string.IsNullOrWhiteSpace(content) ? new JObject() : JObject.Parse(content);
            }
            else config = new JObject();

            if (!(config["mcp"] is JObject))
                config["mcp"] = new JObject();

            ((JObject)config["mcp"])[GxBrainMcpName] = new JObject
            {
                ["type"] = "remote",
                ["url"] = $"http://localhost:{port}",
                ["enabled"] = true,
                // Identifica esta conexión como Terminal ante el servidor MCP de GxBrain — así se
                // distingue de forma confiable del opencode serve que GxBrain lanza para el Chat.
                ["headers"] = new JObject { ["X-GxBrain-Origin"] = "terminal" }
            };

            File.WriteAllText(path, config.ToString(Formatting.Indented));
        }

        // Quita la entrada gxbrain del opencode.json local. true si el archivo existe.
        static bool RemoveLocalEntry(string dir)
        {
            var path = Path.Combine(dir, "opencode.json");
            if (!File.Exists(path)) return false;
            var content = File.ReadAllText(path);
            var config = string.IsNullOrWhiteSpace(content) ? new JObject() : JObject.Parse(content);
            if (config["mcp"] is JObject mcp && mcp.ContainsKey(GxBrainMcpName))
            {
                mcp.Remove(GxBrainMcpName);
                if (!mcp.HasValues) config.Remove("mcp");
                File.WriteAllText(path, config.ToString(Formatting.Indented));
            }
            return true;
        }

        // cwd esperado: <kb>\<env>\web\GxBrain  → nombre de la KB = 3 niveles arriba.
        static string GetKbName(string dir)
        {
            try
            {
                var di = new DirectoryInfo(dir);
                var kb = di.Parent?.Parent?.Parent;
                return kb != null ? kb.Name : di.Name;
            }
            catch { return dir; }
        }

        static void RenderHeader()
        {
            Console.WriteLine();
            Console.WriteLine("  ────────────────────────────");
            Console.WriteLine("   GxBrain — MCP Connect");
            Console.WriteLine("  ────────────────────────────");
        }

        static void ShowHelp()
        {
            Console.WriteLine();
            Console.WriteLine("GxBrain Connect — conecta opencode al MCP de la KB de esta carpeta.");
            Console.WriteLine();
            Console.WriteLine("Uso:");
            Console.WriteLine("  GxBrain.Connect.exe              Conecta: escribe opencode.json local con el puerto del MCP.");
            Console.WriteLine("  GxBrain.Connect.exe disconnect  Quita la entrada gxbrain del opencode.json local.");
            Console.WriteLine("  GxBrain.Connect.exe --help      Muestra esta ayuda.");
            Console.WriteLine();
            Console.WriteLine("Ejecuta el comando desde la carpeta web/GxBrain de la KB. Luego usa 'opencode'.");
            Console.WriteLine();
        }
    }
}
