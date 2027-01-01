using System;
using System.IO;
using GxBrain.Nexus.Connect.Update;

namespace GxBrain.Nexus.Connect
{
    class Program
    {
        static int Main(string[] args)
        {
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* consola redirigida */ }

            if (args.Length > 0)
            {
                var cmd = args[0].ToLowerInvariant();
                if (cmd == "--help" || cmd == "-h" || cmd == "help") { ShowHelp(); return 0; }
                if (cmd == "conectar") return GenericConnectCommand.Run(Environment.CurrentDirectory);
                if (cmd == "disconnect") return Disconnect(Environment.CurrentDirectory) ? 0 : 1;
                if (cmd == "update") return UpdateCommands.Run(args);
                if (cmd == "config" || cmd == "login" || cmd == "logout") return RunTerminalCommand(cmd, args);
            }

            return Connect(Environment.CurrentDirectory) ? 0 : 1;
        }

        // config [get | set <opción> <valor>], login, logout: hablan con el servidor de GxBrain de la KB.
        static int RunTerminalCommand(string cmd, string[] args)
        {
            var portFile = PortLocator.FindPortFile(Environment.CurrentDirectory);
            var port = PortLocator.ReadPort(portFile);
            if (port == null)
            {
                Ui.Header("Configuración");
                Ui.Error("No se encontró GxBrain para esta carpeta (falta web\\GxBrain\\mcp_port.txt).");
                Console.WriteLine("  Ejecuta el comando desde la carpeta Web de la KB (o una subcarpeta) con GeneXus abierto.");
                Console.WriteLine();
                return 1;
            }
            var api = new GxBrainApi(port);
            var kbLabel = $"puerto {port}";

            switch (cmd)
            {
                case "login":  return LoginFlow.Login(api) ? 0 : 1;
                case "logout": return LoginFlow.Logout(api) ? 0 : 1;
            }

            var sub = args.Length > 1 ? args[1].ToLowerInvariant() : "";
            if (sub == "get") return ConfigCommands.Print(api);
            if (sub == "set")
            {
                if (args.Length < 3) { Ui.Error("Uso: GxBrain.Connect config set <opción> <valor>"); return 1; }
                var value = args.Length > 3 ? string.Join(" ", args, 3, args.Length - 3) : "";
                return ConfigCommands.Set(api, args[2], value);
            }
            return ConfigMenu.Run(api, kbLabel);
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
            var path = Path.Combine(dir, OpenCodeMcpConfig.FileName);
            var existing = File.Exists(path) ? File.ReadAllText(path) : null;
            var merged = OpenCodeMcpConfig.Merge(existing, int.Parse(port), OpenCodeVersion.Major());
            if (merged != null) File.WriteAllText(path, merged);
        }

        // Quita la entrada gxbrain del opencode.json local. true si el archivo existe.
        static bool RemoveLocalEntry(string dir)
        {
            var path = Path.Combine(dir, OpenCodeMcpConfig.FileName);
            if (!File.Exists(path)) return false;
            var updated = OpenCodeMcpConfig.Remove(File.ReadAllText(path));
            if (updated != null) File.WriteAllText(path, updated);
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
            Console.WriteLine("  GxBrain.Connect.exe conectar    Muestra cómo conectar cualquier otro cliente MCP (no escribe nada).");
            Console.WriteLine("  GxBrain.Connect.exe disconnect  Quita la entrada gxbrain del opencode.json local.");
            Console.WriteLine("  GxBrain.Connect.exe --help      Muestra esta ayuda.");
            Console.WriteLine();
            Console.WriteLine("Configuración y sesión (desde la carpeta Web de la KB o una subcarpeta, con GeneXus abierto):");
            Console.WriteLine("  GxBrain.Connect.exe config                     Menú para ver y cambiar las opciones del panel.");
            Console.WriteLine("  GxBrain.Connect.exe config get                 Muestra la configuración y lista los valores válidos de tone y language.");
            Console.WriteLine("  GxBrain.Connect.exe config set <opción> <valor>  Cambia una opción (ej: config set readonly false).");
            Console.WriteLine("  GxBrain.Connect.exe login                      Inicia sesión con GitHub.");
            Console.WriteLine("  GxBrain.Connect.exe logout                     Cierra la sesión de GitHub.");
            Console.WriteLine();
            Console.WriteLine("Actualización (desde la carpeta Web de la KB, con GeneXus abierto):");
            Console.WriteLine("  GxBrain.Connect.exe update [check]             Muestra si hay una versión nueva y sus novedades.");
            Console.WriteLine("  GxBrain.Connect.exe update install             Descarga, verifica e instala (con respaldo) al cerrar GeneXus.");
            Console.WriteLine("  GxBrain.Connect.exe update skip                No vuelve a preguntar por la versión nueva.");
            Console.WriteLine();
            Console.WriteLine("Opciones: readonly, language, tone, chatModel, agentModel, enableLogging, chatTimeoutSeconds,");
            Console.WriteLine("docsExcludedObjects. Cambiarlas exige sesión de GitHub; desactivar readonly pide confirmación en GeneXus.");
            Console.WriteLine();
            Console.WriteLine("Conectar opencode: ejecuta sin argumentos desde la carpeta web/GxBrain de la KB. Luego usa 'opencode'.");
            Console.WriteLine();
        }
    }
}
