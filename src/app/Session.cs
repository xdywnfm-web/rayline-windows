using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Rayline
{
    /// One run of the core, kvant.exe as it came. It says in its log what the window has to know.
    sealed class CoreRun
    {
        readonly Helper helper;
        readonly TaskCompletionSource<string> ready = new TaskCompletionSource<string>();
        string last = "";
        public int Id { get { return helper.Id; } }
        /// All of them come on threads of the pool.
        public Action<string> OnReason;
        public Action<bool> OnUdp;
        public Action OnGone;

        public CoreRun(string arguments, string folder)
        {
            helper = new Helper(Names.CoreFile, arguments, folder) { OnLine = Hear, OnExit = Ended };
        }
        void Hear(string line)
        {
            if (line.StartsWith("Error:")) last = line;
            if (line.Contains(" Kvant ready ")) ready.TrySetResult(null);
            else if (line.Contains("UDP does not get through")) Tell(false);
            else if (line.Contains("UDP gets through")) Tell(true);
            else
            {
                string reason = Reason(line);
                if (reason != null && OnReason != null) OnReason(reason);
            }
            if (line.Contains("os error")) last += " " + line.Trim();
        }
        void Tell(bool works) { if (OnUdp != null) OnUdp(works); }
        /// A code of src/fault.rs at the end of a warning.
        public static string Reason(string line)
        {
            var found = Regex.Match(line, "^\\S+\\s+WARN .* reason=\"([a-z-]+)\"");
            return found.Success ? found.Groups[1].Value : null;
        }
        void Ended(int code)
        {
            if (!ready.TrySetResult(last.Length == 0 ? "Error:" : last) && OnGone != null) OnGone();
        }
        /// Null when it serves, else what it said.
        public async Task<string> Start()
        {
            helper.Start();
            var first = await Task.WhenAny(ready.Task, Task.Delay(15000));
            if (first != ready.Task) { helper.Kill(); return "slow"; }
            return ready.Task.Result;
        }
        public static bool IsPort(string error)
        {
            return error.Contains("another program already answers") || error.Contains("cannot listen on");
        }
        /// Softly, so that the network sees the end of a visit and not a crash.
        public void Stop(int milliseconds = 2500) { helper.Stop(milliseconds); helper.WaitForEnd(3000); }
    }

    /// Xray between the programs of this computer and the core: it understands the requests for pages
    /// without encryption, which the core does not, and it counts what goes through.
    sealed class BridgeRun
    {
        readonly Helper helper;
        readonly int port, counter;
        bool wanted = true;
        public Action OnGone;

        public BridgeRun(string home, int port, int corePort)
        {
            this.port = port;
            counter = Ports.Any();
            string file = Path.Combine(home, "sites.json");
            File.WriteAllText(file, Settings(File.ReadAllText(Path.Combine(Names.Folder, "sites.json")), port, corePort, counter), new UTF8Encoding(false));
            helper = new Helper(Names.BridgeFile, "run -c sites.json", home) { OnExit = code => { if (wanted && OnGone != null) OnGone(); } };
        }
        /// bridge/sites.json with the ports of now. It also takes SOCKS5 on the same port, with UDP,
        /// for programs that somebody has set up by hand.
        public static string Settings(string template, int port, int corePort, int counter)
        {
            var all = Json.Parse(template);
            var inbound = all["inbounds"].Items.First();
            inbound["protocol"] = "mixed";
            inbound["listen"] = "127.0.0.1";
            inbound["port"] = port;
            inbound["settings"] = Json.Parse("{\"udp\": true, \"ip\": \"127.0.0.1\"}");
            all["outbounds"].Items.First()["settings"]["port"] = corePort;
            all["stats"] = Json.Object();
            all["policy"] = Json.Parse("{\"system\": {\"statsInboundUplink\": true, \"statsInboundDownlink\": true}}");
            all["metrics"] = Json.Parse("{\"tag\": \"metrics\", \"listen\": \"127.0.0.1:" + counter + "\"}");
            return all.ToString();
        }
        public async Task<bool> Start()
        {
            helper.Start();
            for (int i = 0; i < 100; i++)
            {
                if (!helper.IsRunning) return false;
                if (await Ports.Answers(port)) return true;
                await Task.Delay(100);
            }
            return false;
        }
        /// Bytes to the sites and from them. Nothing if it does not answer.
        public async Task<KeyValuePair<long, long>?> Count()
        {
            try
            {
                var ask = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + counter + "/debug/vars");
                ask.Proxy = null;
                ask.Timeout = 900;
                using (var answer = await ask.GetResponseAsync())
                using (var reader = new StreamReader(answer.GetResponseStream()))
                {
                    string text = await reader.ReadToEndAsync();
                    var up = Regex.Match(text, "\"sites\":\\s*\\{[^}]*\"uplink\":\\s*(\\d+)");
                    var down = Regex.Match(text, "\"sites\":\\s*\\{[^}]*\"downlink\":\\s*(\\d+)");
                    if (!up.Success || !down.Success) return new KeyValuePair<long, long>(0, 0);
                    return new KeyValuePair<long, long>(long.Parse(up.Groups[1].Value), long.Parse(down.Groups[1].Value));
                }
            }
            catch (WebException) { return null; }
            catch (IOException) { return null; }
        }
        public void Kill() { wanted = false; helper.Kill(); helper.WaitForEnd(3000); }
    }

    static class Ports
    {
        /// Nobody listens there, and Windows has not kept it for itself (10013).
        public static bool IsFree(int port)
        {
            var l = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
            try { l.Start(); return true; } catch (SocketException) { return false; } finally { l.Stop(); }
        }
        /// The wanted one, else one close to it.
        public static int Near(int port, ICollection<int> taken)
        {
            return new[] { port }.Concat(Enumerable.Range(1, 40).Select(i => port + i)).Concat(Enumerable.Range(1, 40).Select(i => port - i))
                .Concat(Enumerable.Range(0, 200).Select(i => 20080 + 7 * i))
                .FirstOrDefault(p => Port.IsGood(p) && !taken.Contains(p) && IsFree(p));
        }
        public static int Any()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            try { return ((IPEndPoint)l.LocalEndpoint).Port; } finally { l.Stop(); }
        }
        public static async Task<bool> Answers(int port)
        {
            using (var c = new TcpClient(AddressFamily.InterNetwork))
                try
                {
                    var connect = c.ConnectAsync(IPAddress.Loopback, port);
                    if (await Task.WhenAny(connect, Task.Delay(1000)) != connect) { var late = connect.ContinueWith(t => t.Exception); return false; }
                    await connect;
                    return true;
                }
                catch (SocketException) { return false; }
        }
    }
}
