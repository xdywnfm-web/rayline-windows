using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rayline
{
    /// What only an administrator may do, so that the window needs no such rights and Windows does not
    /// ask at every start. It runs only while somebody needs it.
    ///
    /// It does as little as possible for whoever asks: the ports and addresses are checked, both
    /// programs lie in a folder that only administrators can change, and the settings are its own.
    sealed class Service : ServiceBase
    {
        public static string State { get { return Path.Combine(Names.Folder, "state"); } }
        readonly ManualResetEvent ending = new ManualResetEvent(false);
        Thread thread;

        static void Main() { Run(new Service()); }
        Service()
        {
            ServiceName = Names.Service;
            CanShutdown = true;
            AutoLog = false;
        }
        protected override void OnStart(string[] args)
        {
            thread = new Thread(Serve) { IsBackground = true };
            thread.Start();
        }
        protected override void OnStop()
        {
            ending.Set();
            RequestAdditionalTime(20000);
            if (thread != null) thread.Join(18000);
        }
        protected override void OnShutdown() { OnStop(); }

        void Serve()
        {
            try
            {
                Directory.CreateDirectory(State);
                Log.Open(Path.Combine(State, "log.txt"));
                Log.Note("start, " + Names.Version);
                Routes.Tidy();
                while (true)
                {
                    using (var pipe = Create())
                    {
                        var come = pipe.BeginWaitForConnection(null, null);
                        // Nobody needs it now, and the next one starts it again.
                        int first = WaitHandle.WaitAny(new[] { ending, come.AsyncWaitHandle }, 60000);
                        if (first != 1) break;
                        pipe.EndWaitForConnection(come);
                        if (IsOurs(pipe)) Talk(pipe);
                        else Log.Note("an unknown program was refused");
                    }
                    if (ending.WaitOne(0)) break;
                }
            }
            catch (Exception error) { Log.Note("end: " + error.GetType().Name + " " + Tunnel.Plain(error.Message)); }
            Log.Note("stop");
            if (!ending.WaitOne(0)) ThreadPool.QueueUserWorkItem(_ => Stop());
        }
        static NamedPipeServerStream Create()
        {
            var who = new PipeSecurity();
            // Not over the network, and only who sits at this computer.
            who.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl, AccessControlType.Deny));
            who.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                PipeAccessRights.FullControl, AccessControlType.Allow));
            who.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null),
                PipeAccessRights.ReadWrite, AccessControlType.Allow));
            return new NamedPipeServerStream(Names.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 4096, 4096, who);
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out int id);
        static bool IsOurs(NamedPipeServerStream pipe)
        {
            int id;
            return GetNamedPipeClientProcessId(pipe.SafePipeHandle, out id) &&
                string.Equals(Routes.FileOf(id), Names.AppFile, StringComparison.OrdinalIgnoreCase);
        }

        /// One question, and then the states of the tunnel until the window says stop or is gone.
        void Talk(NamedPipeServerStream pipe)
        {
            using (var stop = new ManualResetEvent(false))
            {
                var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 1024, true);
                var ask = reader.ReadLineAsync();
                if (!Finished(ask, 5000)) return;
                var words = Json.TryParse(ask.Result);
                int port;
                List<IPAddress> servers;
                if (words == null || !Understand(words, out port, out servers))
                {
                    Say(pipe, "off", "arguments", null);
                    return;
                }
                // The end of the window closes the pipe, and that is a stop as well.
                var leash = Task.Run(() =>
                {
                    try { while (true) { var line = reader.ReadLine(); if (line == null || line.Contains("stop")) break; } }
                    catch (IOException) { }
                    catch (ObjectDisposedException) { }
                    try { stop.Set(); } catch (ObjectDisposedException) { }
                });
                var end = ThreadPool.RegisterWaitForSingleObject(ending, (_, late) => { try { stop.Set(); } catch (ObjectDisposedException) { } }, null, -1, true);
                new Tunnel(port, servers, stop, (state, why, ip) => Say(pipe, state, why, ip)).Run();
                end.Unregister(null);
                try { pipe.WaitForPipeDrain(); } catch (IOException) { } catch (ObjectDisposedException) { }
                pipe.Dispose();
                Finished(leash, 2000);
            }
        }
        static bool Finished(Task task, int milliseconds)
        {
            try { return task.Wait(milliseconds); } catch (AggregateException) { return false; }
        }
        static bool Understand(Json words, out int port, out List<IPAddress> servers)
        {
            port = (int)words["port"].AsLong();
            servers = new List<IPAddress>();
            foreach (var item in words["servers"].Items)
            {
                IPAddress one;
                if (item.AsText == null || !IPAddress.TryParse(item.AsText, out one)) return false;
                if (IPAddress.Any.Equals(one) || IPAddress.IPv6Any.Equals(one) || one.IsIPv6Multicast) return false;
                if (!servers.Contains(one)) servers.Add(one);
            }
            return words["do"].AsText == "start" && port >= 1024 && port <= 65535 && servers.Count >= 1 && servers.Count <= 16;
        }
        static void Say(Stream pipe, string state, string why, string ip)
        {
            var line = Json.Object();
            line["state"] = state;
            line["why"] = why;
            line["ip"] = ip;
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            try { pipe.WriteAsync(bytes, 0, bytes.Length).Wait(2000); }
            catch (AggregateException) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }
    }
}
