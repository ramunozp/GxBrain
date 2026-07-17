using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Logging;

namespace GxBrain.Nexus.Panel
{
    // Dos pipes unidireccionales para evitar deadlock de ReadFile/WriteFile concurrentes
    // sobre el mismo handle sincrono en Win32:
    //   _Cmd: GeneXus → BrowserHost  (Out-only client)
    //   _Evt: BrowserHost → GeneXus  (In-only client, ReaderLoop)
    public class PipeBrowserClient : IDisposable
    {
        private static readonly GxLogger Log = GxLogger.For<PipeBrowserClient>();

        private const string CmdPipeName = "GxBrainBrowserHost_Cmd";
        private const string EvtPipeName = "GxBrainBrowserHost_Evt";

        private NamedPipeClientStream _cmdPipe;
        private StreamWriter          _cmdWriter;
        private NamedPipeClientStream _evtPipe;
        private StreamReader          _evtReader;

        private volatile bool _connected;
        private readonly object _cmdLock = new object();

        public event Action<string> OnMessageReceived;
        public bool IsConnected => _connected;

        public bool Connect(int timeoutMs = 30000)
        {
            var startMs = Environment.TickCount;
            int attempt = 0;

            // Conectar pipe de comandos (Out-only)
            while (Environment.TickCount - startMs < timeoutMs)
            {
                attempt++;
                try
                {
                    _cmdPipe = new NamedPipeClientStream(".", CmdPipeName, PipeDirection.Out);
                    _cmdPipe.Connect(5000);
                    _cmdWriter = new StreamWriter(_cmdPipe, Encoding.UTF8, 4096, true) { AutoFlush = true };
                    Log.Info("[PipeBrowserClient] CmdPipe connected after " + attempt + " attempts");
                    break;
                }
                catch (Exception ex)
                {
                    var elapsed = Environment.TickCount - startMs;
                    Log.Info("[PipeBrowserClient] CmdPipe attempt " + attempt + " failed after " + elapsed + "ms: " + ex.Message);
                    if (_cmdPipe != null) { try { _cmdPipe.Dispose(); } catch { } _cmdPipe = null; }
                    Thread.Sleep(500);
                }
            }

            if (_cmdPipe == null || !_cmdPipe.IsConnected)
            {
                Log.Warn("[PipeBrowserClient] CmdPipe: todos los intentos fallaron.");
                return false;
            }

            // Conectar pipe de eventos (In-only) — BrowserHost lo inicia en paralelo
            var evtDeadline = Environment.TickCount + Math.Max(5000, timeoutMs - (Environment.TickCount - startMs));
            int evtAttempt  = 0;
            while (Environment.TickCount < evtDeadline)
            {
                evtAttempt++;
                try
                {
                    _evtPipe   = new NamedPipeClientStream(".", EvtPipeName, PipeDirection.In);
                    _evtPipe.Connect(3000);
                    _evtReader = new StreamReader(_evtPipe, Encoding.UTF8, false, 4096, true);
                    Log.Info("[PipeBrowserClient] EvtPipe connected after " + evtAttempt + " attempts");
                    break;
                }
                catch (Exception ex)
                {
                    Log.Info("[PipeBrowserClient] EvtPipe attempt " + evtAttempt + " failed: " + ex.Message);
                    if (_evtPipe != null) { try { _evtPipe.Dispose(); } catch { } _evtPipe = null; }
                    Thread.Sleep(500);
                }
            }

            if (_evtPipe == null || !_evtPipe.IsConnected)
            {
                Log.Warn("[PipeBrowserClient] EvtPipe no disponible — sin back-channel.");
                // Continuar igual: comandos funcionan, solo sin eventos de vuelta
            }
            else
            {
                var readerThread = new Thread(ReaderLoop) { IsBackground = true, Name = "PipeEvtReader" };
                readerThread.Start();
            }

            _connected = true;
            return true;
        }

        private void ReaderLoop()
        {
            try
            {
                while (_connected)
                {
                    string line;
                    try { line = _evtReader?.ReadLine(); }
                    catch { break; }
                    if (line == null) break;
                    if (!line.StartsWith("webmsg|")) continue;
                    var json = line.Substring(7);
                    try { OnMessageReceived?.Invoke(json); }
                    catch (Exception ex) { Log.Warn("[PipeBrowserClient] OnMessageReceived error: " + ex.Message); }
                }
            }
            catch (Exception ex) { Log.Warn("[PipeBrowserClient] ReaderLoop error: " + ex.Message); }
        }

        public async Task<bool> ConnectAsync(int timeoutMs = 5000)
        {
            return await Task.Run(() => Connect(timeoutMs));
        }

        public void SendCommand(string type, string payload = null)
        {
            lock (_cmdLock)
            {
                if (!_connected || _cmdWriter == null) return;
                try
                {
                    var cmd = payload != null ? type + "|" + payload : type;
                    _cmdWriter.WriteLine(cmd);
                    Log.Debug("[PipeBrowserClient] Sent: " + cmd);
                }
                catch (Exception ex)
                {
                    Log.Error("[PipeBrowserClient] SendCommand failed", ex);
                    _connected = false;
                }
            }
        }

        public void NavigateToString(string html)
        {
            SendCommand("navigate", Convert.ToBase64String(Encoding.UTF8.GetBytes(html ?? "")));
        }

        public void ExecuteScript(string js)
        {
            SendCommand("execute", Convert.ToBase64String(Encoding.UTF8.GetBytes(js ?? "")));
        }

        public void PostMessage(string msg)
        {
            SendCommand("sendmsg", Convert.ToBase64String(Encoding.UTF8.GetBytes(msg ?? "")));
        }

        public void Dispose()
        {
            _connected = false;
            lock (_cmdLock)
            {
                try { _cmdWriter?.Close(); _cmdWriter?.Dispose(); } catch { }
                try { _cmdPipe?.Close(); _cmdPipe?.Dispose(); } catch { }
                _cmdWriter = null;
                _cmdPipe   = null;
            }
            try { _evtReader?.Close(); _evtReader?.Dispose(); } catch { }
            try { _evtPipe?.Close(); _evtPipe?.Dispose(); } catch { }
            _evtReader = null;
            _evtPipe   = null;
            Log.Info("[PipeBrowserClient] Disposed");
        }
    }
}
