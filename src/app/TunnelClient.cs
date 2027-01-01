using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Threading.Tasks;

namespace Rayline
{
    /// The window's side of the service, see Service.cs. As long as the pipe is open, all traffic goes
    /// through the tunnel, so the end of this program is a stop as well.
    sealed class TunnelClient
    {
        /// The state and, at the end, why. On a thread of the pool.
        public Action<string, string> OnState;
        NamedPipeClientStream pipe;
        volatile bool closing;
        bool over;

        public static bool IsInstalled
        {
            get
            {
                try { using (var s = new ServiceController(Names.Service)) { var status = s.Status; return true; } }
                catch (InvalidOperationException) { return false; }
            }
        }
        public void Start(int port, List<string> servers) { Task.Run(() => Run(port, servers)); }
        void Run(int port, List<string> servers)
        {
            string why = "lost";
            try
            {
                if (!Wake()) { End("failed"); return; }
                pipe = new NamedPipeClientStream(".", Names.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
                // Another window has the only place.
                try { pipe.Connect(8000); } catch (System.TimeoutException) { End("busy"); return; }
                var ask = Json.Object();
                ask["do"] = "start";
                ask["port"] = port;
                ask["servers"] = Json.List(servers.Select(Json.Text).ToArray());
                Write(ask.ToString());
                if (closing) Write("stop");
                using (var reader = new StreamReader(pipe, new UTF8Encoding(false)))
                    while (true)
                    {
                        string line = reader.ReadLine();
                        if (line == null) break;
                        var said = Json.TryParse(line);
                        if (said == null) continue;
                        string state = said["state"].AsText;
                        if (state == "off") { why = said["why"].AsText; break; }
                        if (!closing && OnState != null) OnState(state, said["why"].AsText);
                    }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            catch (UnauthorizedAccessException) { why = "failed"; }
            End(why);
        }
        /// It runs only when somebody needs it. Everybody who sits here may start it.
        static bool Wake()
        {
            try
            {
                using (var s = new ServiceController(Names.Service))
                {
                    for (int i = 0; i < 3; i++)
                    {
                        s.Refresh();
                        if (s.Status == ServiceControllerStatus.Running) return true;
                        if (s.Status == ServiceControllerStatus.StopPending) s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                        try { s.Start(); } catch (InvalidOperationException) when (i < 2) { }
                        try { s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10)); return true; }
                        catch (System.ServiceProcess.TimeoutException) { }
                    }
                }
            }
            catch (InvalidOperationException e) { Log.Note("service: " + (e.InnerException is Win32Exception ? ((Win32Exception)e.InnerException).NativeErrorCode.ToString() : "not there")); }
            catch (System.ServiceProcess.TimeoutException) { Log.Note("service: slow"); }
            return false;
        }
        void Write(string line)
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            pipe.WriteAsync(bytes, 0, bytes.Length).Wait(3000);
        }
        /// The end comes as the state `off`.
        public void Stop()
        {
            if (closing) return;
            closing = true;
            Task.Run(async () =>
            {
                try { if (pipe != null && pipe.IsConnected) Write("stop"); }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException || e is AggregateException) { }
                await Task.Delay(20000);
                if (pipe != null) pipe.Dispose();
                End("stuck");
            });
        }
        /// Without a word, when Windows ends.
        public void Drop() { closing = true; var p = pipe; if (p != null) p.Dispose(); }
        void End(string why)
        {
            lock (this) { if (over) return; over = true; }
            if (pipe != null) pipe.Dispose();
            if (OnState != null) OnState("off", closing ? "done" : why ?? "failed");
        }
    }
}
