using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Validation;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.LoginTools;

namespace GxBrain.Nexus.Plugin.Mcp.Runner
{
    /// <summary>
    /// Lanza y supervisa <c>opencode serve</c> para el Chat (puerto 4100+hash). Mata el árbol de
    /// procesos vía Job Object cuando genexus.exe cierra. Solo para el Chat — el Terminal usa el
    /// opencode propio del usuario.
    /// </summary>
    public class OpenCodeServeRunner : IDisposable
    {
        private static readonly GxLogger Log = GxLogger.For<OpenCodeServeRunner>();

        private readonly string _opencodePath;
        // Sin esto, dos llamadas concurrentes a EnsureRunning (ej. el pre-fetch de "thinking phrases"
        // y DecomposeIntoPhases disparando casi al mismo tiempo) pueden pisarse intentando levantar
        // el mismo proceso opencode serve en paralelo — BeginOutputReadLine() no es reentrante y la
        // segunda llamada revienta con "An async read operation has already been started".
        private readonly object _syncRoot = new object();
        private Process _process;
        private string _detectedUrl;
        private IntPtr _jobHandle = IntPtr.Zero;
        private string _servePassword;
        private readonly ILoginService _login;

        /// <summary>Lanza si no hay sesión de GitHub: ningún camino levanta opencode ni llama al modelo sin ella.</summary>
        public void EnsureSessionAllowed()
        {
            if (LoginGuard.IsAllowed(_login)) return;
            Log.Warn($"[Login] opencode serve (puerto {_servePort}) bloqueado: no hay sesión de GitHub.");
            throw new InvalidOperationException(LoginToolNames.RequiredMessage);
        }

        // ── Win32 Job Object — mata el árbol de procesos cuando genexus.exe cierra ──
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, ref JobObjectExtendedLimitInformation info, int cbJobObjectInfoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        private const int JobObjectExtendedLimitInformationClass = 9;
        private const uint JobObjectLimitKillOnJobClose = 0x2000;

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters { public ulong ReadOp, WriteOp, OtherOp, ReadBytes, WriteBytes, OtherBytes; }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobObjectBasicLimitInformation
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags, MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public IntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobObjectExtendedLimitInformation
        {
            public JobObjectBasicLimitInformation BasicLimitInformation;
            public IoCounters IoInfo;
            public IntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        private static readonly Regex UrlPattern =
            new Regex(@"listening on\s+(https?://\S+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Puerto del serve — configurable por instancia para aislar múltiples KBs
        private int _servePort = 4096;

        public void SetPort(int port) { _servePort = port; }

        // Contraseña Basic (usuario "opencode") con la que arranca el proceso. Se genera al construir el
        // runner y NO cambia mientras viva la instancia: un reinicio/re-spawn del serve la reutiliza, así
        // el cliente HTTP (que la lee de aquí en cada request) nunca queda desfasado. Nunca se loguea.
        public string ServePassword => _servePassword;

        public void SetServePassword(string password)
        {
            if (string.IsNullOrEmpty(password)) return;
            _servePassword = password;
        }

        // 32 bytes criptográficos → base64url (sin '+', '/', '=').
        public static string GeneratePassword()
        {
            var bytes = new byte[32];
            using (var rng = new System.Security.Cryptography.RNGCryptoServiceProvider())
                rng.GetBytes(bytes);
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public string ServeUrl
        {
            get
            {
                if (!string.IsNullOrEmpty(_detectedUrl))
                    return _detectedUrl;
                return $"http://localhost:{_servePort}/";
            }
        }
        public string OpenCodePath => _opencodePath;
        public bool   IsRunning
        {
            get
            {
                try { return _process != null && !_process.HasExited; }
                catch (Exception ex) { Log.Warn($"[IsRunning] no se pudo consultar el proceso: {ex.Message}."); return false; }
            }
        }

        private int _runningOnPort;
        public int RunningOnPort => _runningOnPort;

        public Dictionary<string, string> ExtraEnvVars { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private bool IsPortCorrect()
        {
            try { if (_process == null || _process.HasExited) return false; }
            catch (Exception ex) { Log.Warn($"[IsPortCorrect] no se pudo consultar el proceso: {ex.Message}."); return false; }
            try
            {
                // Se llama a netstat directo (sin cmd.exe ni pipe a findstr): el filtro por puerto/estado
                // se hace aquí en C#, sin construir un comando de shell por interpolación de string.
                var psi = new ProcessStartInfo("netstat", "-ano")
                {
                    UseShellExecute        = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow         = true
                };
                using (var p = Process.Start(psi))
                {
                    var output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(3000);
                    var portSuffix = ":" + _servePort;
                    foreach (var line in output.Split('\n'))
                    {
                        var l = line.Trim();
                        if (!l.Contains("LISTENING")) continue;
                        var parts = l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length < 2 || !parts[1].EndsWith(portSuffix, StringComparison.Ordinal)) continue;
                        if (int.TryParse(parts[parts.Length - 1], out int pid) && pid == _process.Id)
                        {
                            _runningOnPort = _servePort;
                            return true;
                        }
                    }
                }
                Log.Warn($"[MCP:SERVE] Serve corriendo en PID {_process.Id} pero NO escucha puerto {_servePort}.");
                _runningOnPort = 0;
                return false;
            }
            catch (Exception ex)
            {
                Log.Warn($"[MCP:SERVE] IsPortCorrect: {ex.Message}");
                return false;
            }
        }

        // Levanta el serve. Siempre arranca el propio — no reutiliza ni adopta serves externos
        // (CWD/opencode.json incorrecto y contraseña desconocida): KillProcessOnPort mata lo que escuche en
        // el puerto antes de Start, y el proceso nuevo nace con la contraseña de ESTE runner.
        public void EnsureRunning(string workingDirectory = null)
        {
            EnsureSessionAllowed();
            EnsureRunningCore(workingDirectory);
        }

        /// <summary>
        /// Única ruta libre del login (decisión del usuario): el chequeo de modelos gratis al arrancar.
        /// La usa solo <see cref="OpenCodeHttpClient.FetchModelCatalogJson"/>; el resto pasa por EnsureRunning.
        /// </summary>
        public void EnsureRunningForModelHealthCheck(string workingDirectory = null) => EnsureRunningCore(workingDirectory);

        private void EnsureRunningCore(string workingDirectory)
        {
            lock (_syncRoot)
            {
                if (IsRunning && IsPortCorrect())
                {
                    Log.Debug($"[MCP:SERVE] EnsureRunning → SKIP (proceso activo en puerto {_servePort}).");
                    return;
                }

                if (IsRunning && !IsPortCorrect())
                {
                    Log.Warn($"[MCP:SERVE] Serve en puerto incorrecto. Reiniciando...");
                    Stop();
                }

                KillProcessOnPort(_servePort);
                Log.Info($"[MCP:SERVE] Iniciando serve en puerto {_servePort}.");
                StartCore(workingDirectory, 45);
            }
        }

        private void KillProcessOnPort(int port)
        {
            try
            {
                var psi = new ProcessStartInfo("cmd.exe", $"/c netstat -ano | findstr :{port}")
                {
                    UseShellExecute        = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow         = true
                };
                using (var p = Process.Start(psi))
                {
                    var output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(3000);
                    foreach (var line in output.Split('\n'))
                    {
                        var l = line.Trim();
                        if (!l.Contains("LISTENING")) continue;
                        var parts = l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length > 0 && int.TryParse(parts[parts.Length - 1], out int pid))
                        {
                            Log.Info($"[MCP:SERVE] Terminando proceso en puerto {port}: PID {pid}.");
                            KillProcessTree(pid);
                            Thread.Sleep(500);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[MCP:SERVE] KillProcessOnPort({port}): {ex.Message}");
            }
        }

        public OpenCodeServeRunner(string opencodePath = null, ILoginService login = null)
        {
            _login = login; // null = el serve no arranca (LoginGuard falla cerrado)
            _opencodePath = string.IsNullOrWhiteSpace(opencodePath)
                ? ResolveOpenCodePath()
                : opencodePath;
            _servePassword = GeneratePassword();
        }

        private static string ResolveOpenCodePath()
        {
            var located = GxBrain.Nexus.Panel.OpenCodeLocator.Locate();
            if (located != null) return located;
            Log.Error("[MCP:SERVE] " + GxBrain.Nexus.Panel.OpenCodeLocator.NotFoundHint + ". Usando 'opencode' literal.");
            return "opencode";
        }

        public void Start(string workingDirectory = null, int startupTimeoutSeconds = 45)
        {
            EnsureSessionAllowed();
            StartCore(workingDirectory, startupTimeoutSeconds);
        }

        private void StartCore(string workingDirectory, int startupTimeoutSeconds)
        {
            lock (_syncRoot)
            {
            if (IsRunning)
            {
                Log.Warn("OpenCodeServeRunner ya está corriendo.");
                return;
            }

            Log.Info($"[MCP:SERVE] Iniciando '{_opencodePath} serve --port {_servePort}' en '{workingDirectory ?? "default"}'...");

            var ready = new ManualResetEventSlim(false);

            var psi = new ProcessStartInfo
            {
                FileName               = _opencodePath,
                Arguments              = $"serve --port {_servePort}",
                WorkingDirectory       = workingDirectory ?? string.Empty,
                UseShellExecute        = false,
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                CreateNoWindow         = true
            };

            foreach (var kv in ExtraEnvVars)
                psi.EnvironmentVariables[kv.Key] = kv.Value;

            // Siempre se fija la contraseña: sin ella opencode 2.x genera una aleatoria y responde 401 a todo.
            // opencode 2.x ignora OPENCODE_SERVER_USERNAME: el usuario Basic es siempre "opencode".
            psi.EnvironmentVariables["OPENCODE_SERVER_PASSWORD"] = _servePassword;
            Log.Info($"[MCP:SERVE] Auth Basic habilitada (puerto {_servePort}; contraseña de {_servePassword.Length} caracteres generada por el runner).");

            _process = new Process { StartInfo = psi, EnableRaisingEvents = true };

            // Capturar por valor para que los event handlers siempre refieran a ESTE proceso,
            // no al campo _process que puede ser reemplazado por una nueva instancia antes de que
            // el evento dispare (condición de carrera durante reinicio).
            var capturedProcess = _process;

            capturedProcess.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                Log.Info($"[opencode serve stdout] {e.Data}");

                var match = UrlPattern.Match(e.Data);
                if (match.Success)
                {
                    _detectedUrl = match.Groups[1].Value.TrimEnd('/') + "/";
                    Log.Info($"[MCP:SERVE] URL detectada: {_detectedUrl}.");
                    ready.Set();
                }

                if (!ready.IsSet && (e.Data.IndexOf("ready", StringComparison.OrdinalIgnoreCase) >= 0
                                  || e.Data.IndexOf("listening", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    Log.Info("[MCP:SERVE] Señal de arranque detectada.");
                    ready.Set();
                }
            };

            capturedProcess.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null) Log.Warn($"[opencode serve stderr] {e.Data}");
            };

            capturedProcess.Exited += (_, __) =>
            {
                try { Log.Warn($"[MCP:SERVE] Proceso terminó. ExitCode={capturedProcess.ExitCode}."); }
                catch (Exception ex) { Log.Warn($"[MCP:SERVE] Proceso terminó (ExitCode no disponible: {ex.Message})."); }
                ready.Set();
            };

            _process.Start();
            AssignToJobObject(_process);
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            bool started = ready.Wait(TimeSpan.FromSeconds(startupTimeoutSeconds));

            if (!started || !IsRunning)
                throw new InvalidOperationException(
                    $"opencode serve no arrancó en {startupTimeoutSeconds}s. " +
                    $"Verificar que '{_opencodePath}' está en PATH y configurado.");

            Log.Info($"[MCP:SERVE] Listo. URL={ServeUrl}.");
            }
        }

        private void AssignToJobObject(Process proc)
        {
            try
            {
                if (_jobHandle == IntPtr.Zero)
                {
                    _jobHandle = CreateJobObject(IntPtr.Zero, null);
                    if (_jobHandle == IntPtr.Zero) { Log.Warn("[MCP:SERVE] CreateJobObject falló."); return; }

                    var info = new JobObjectExtendedLimitInformation();
                    info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;
                    int size = Marshal.SizeOf(typeof(JobObjectExtendedLimitInformation));
                    if (!SetInformationJobObject(_jobHandle, JobObjectExtendedLimitInformationClass, ref info, size))
                    {
                        Log.Warn("[MCP:SERVE] SetInformationJobObject falló.");
                        CloseHandle(_jobHandle);
                        _jobHandle = IntPtr.Zero;
                        return;
                    }
                }

                if (!AssignProcessToJobObject(_jobHandle, proc.Handle))
                    Log.Warn("[MCP:SERVE] AssignProcessToJobObject falló.");
                else
                    Log.Info($"[MCP:SERVE] PID {proc.Id} asignado al Job Object (KILL_ON_JOB_CLOSE).");
            }
            catch (Exception ex)
            {
                Log.Warn($"[MCP:SERVE] Error configurando Job Object: {ex.Message}");
            }
        }

        public void Stop()
        {
            lock (_syncRoot)
            {
                if (_process == null) return;
                try
                {
                    if (!_process.HasExited)
                    {
                        KillProcessTree(_process.Id);
                        _process.WaitForExit(3000);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"[MCP:SERVE] Error al detener proceso: {ex.Message}");
                }
                finally
                {
                    try { _process.Dispose(); } catch { /* best-effort */ }
                    _process     = null;
                    _detectedUrl = null;
                    if (_jobHandle != IntPtr.Zero)
                    {
                        CloseHandle(_jobHandle);
                        _jobHandle = IntPtr.Zero;
                    }
                }
                Log.Info("[MCP:SERVE] Detenido.");
            }
        }

        // taskkill /F /T mata el proceso Y todos sus hijos (Kill() en .NET 4.8 solo mata el padre)
        private static void KillProcessTree(int pid)
        {
            try
            {
                var psi = new ProcessStartInfo("taskkill", $"/F /T /PID {pid}")
                {
                    UseShellExecute        = false,
                    CreateNoWindow         = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError  = true
                };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit(5000);
                    Log.Info($"[MCP:SERVE] taskkill PID={pid} ExitCode={p.ExitCode}.");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[MCP:SERVE] KillProcessTree falló: {ex.Message}. Intentando Kill() directo.");
                try { Process.GetProcessById(pid).Kill(); } catch (Exception exKill) { Log.Warn("[MCP:SERVE] Kill() directo falló: " + exKill.Message); }
            }
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
