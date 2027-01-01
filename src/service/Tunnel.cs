using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Rayline
{
    /// All traffic of this computer through the core: TCP, UDP and DNS of every program, calls and
    /// games too. The same as macos/Tunnel/tunnel.sh does there. It ends when the window does not
    /// want it any more or is gone, and then everything is as it was.
    ///
    /// The window hears these states:
    ///   checking   the way is there, now it has to show the address of the server
    ///   on
    ///   waiting    the core or the bridge is gone, and nothing goes out until it is back
    ///   off        and why
    sealed class Tunnel
    {
        public const string Own = "198.18.0.1";
        readonly int port;
        readonly List<IPAddress> servers;
        readonly WaitHandle stop;
        readonly Action<string, string, string> tell;
        string state, why;
        Helper bridge;
        Filter filter;
        ulong card;
        string out4, out6;

        sealed class End : Exception { public End(string why) : base(why) { } }

        public Tunnel(int port, List<IPAddress> servers, WaitHandle stop, Action<string, string, string> tell)
        {
            this.port = port;
            this.servers = servers;
            this.stop = stop;
            this.tell = tell;
        }
        void Say(string now, string reason = null)
        {
            if (now == state && reason == why) return;
            state = now;
            why = reason;
            Log.Note("tunnel: " + now + (reason == null ? "" : ", " + reason));
            tell(now, reason, out4);
        }
        bool Wanted(int pause = 0) { return !stop.WaitOne(pause); }

        public void Run()
        {
            string reason = "done";
            try { Hold(); }
            catch (End end) { reason = end.Message; }
            catch (Exception error)
            {
                Log.Note("failed: " + error.GetType().Name + " " + Plain(error.Message));
                reason = "failed";
            }
            // What came last goes first. The firewall stays until the card is gone, and then the
            // programs find their old way.
            EndBridge();
            Routes.TakeBack();
            if (filter != null) filter.Dispose();
            Routes.ForgetNames();
            Say("off", reason);
        }

        void Hold()
        {
            if (Routes.IsUp(Routes.Ours())) throw new End("busy");
            var gate = Routes.Out();
            if (gate == null) throw new End("offline");
            if (Routes.OtherTunnel(gate, 0)) throw new End("vpn");
            int core = Routes.CoreOn(port);
            if (core == 0) throw new End("core");

            // The address that the server shows to others, for both kinds of targets.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var six = Task.Run(() => Trace.Ask(Trace.Six, port, 6000));
            for (int n = 0; out4 == null; n++)
            {
                if (n == 3) throw new End("server");
                if (!Wanted(n == 0 ? 0 : 1000)) throw new End("done");
                out4 = Trace.Ask(Trace.One, port, 6000) ?? Trace.Ask(Trace.Name, port, 6000);
            }
            out6 = six.Result;
            long asked = clock.ElapsedMilliseconds;
            Say("checking");

            if (!Routes.LeadPast(servers)) throw new End("route");
            filter = new Filter(servers);
            if (!StartBridge())
            {
                if (!Wanted()) throw new End("done");
                // On some computers IPv6 is switched off, and then a card cannot have an address of it. The
                // firewall keeps IPv6 closed in that case.
                EndBridge();
                if (out6 != null) { Log.Note("once more without IPv6"); out6 = null; }
                if (!StartBridge()) throw new End(Wanted() ? "bridge" : "done");
            }
            Routes.ForgetNames();
            Routes.CloseOld(servers, core);
            long there = clock.ElapsedMilliseconds;
            Check();
            Log.Note("ms until the server has answered " + asked + ", the card was there " + there + ", all was checked " + clock.ElapsedMilliseconds);
            Say("on");
            Keep(gate, core);
        }

        /// Three questions at once, now without any proxy: to an address, to a name, and over UDP. A wrong
        /// answer ends it at once. Without an answer the reason is looked for, because whoever sits there
        /// has no network meanwhile.
        void Check()
        {
            string tcp = null, web = null, udp = null;
            for (int n = 0; n < 3; n++)
            {
                if (!Wanted(n == 0 ? 0 : 400)) throw new End("done");
                var a = Task.Run(() => tcp ?? Trace.Ask(Trace.One, 0, 3500));
                var b = Task.Run(() => web ?? Trace.Ask(Trace.Name, 0, 4500));
                var c = Task.Run(() => udp ?? Trace.AskUdp(3000));
                // Whether the core itself still reaches the server, past the tunnel.
                var d = Task.Run(() => web != null || Trace.Ask(Trace.One, port, 4500) != null);
                tcp = a.Result;
                web = b.Result;
                udp = c.Result;
                foreach (var one in new[] { tcp, web, udp })
                    if (one != null && one != out4 && one != out6) throw new End("leak");
                if (tcp != null && web != null && udp != null) break;
                Log.Note("no answer yet: address " + (tcp != null) + ", name " + (web != null) + ", UDP " + (udp != null) + ", core " + d.Result);
                if (!d.Result && tcp == null && web == null && udp == null && n > 0) throw new End("cut");
            }
            // Names and pages work, and nothing can go another way, as the firewall is closed. So one
            // address that does not answer is no reason to refuse.
            if (web == null) throw new End(tcp != null ? "names" : udp != null ? "forged" : "check");
            // Small answers prove little: another filter on this computer can let only them through.
            if (Trace.Weigh(0) == Trace.Flow.Frozen) throw new End("frozen");
        }

        void Keep(Routes.Way gate, int core)
        {
            for (int n = 1; Wanted(state == "on" ? 500 : 200); n++)
            {
                // Without the bridge there is no way out, and it stays like that until it is back. An
                // open call would show the own address otherwise.
                if (!bridge.IsRunning || n % 4 == 0 && !Routes.IsUp(card))
                {
                    Say("waiting", "bridge");
                    Again();
                    continue;
                }
                // Another network, or the computer has slept: the way to the server is a new one.
                var now = Routes.Out();
                if (now == null) gate = null;
                else if (!now.Same(gate) || n % 20 == 0 && !LeadsPast())
                {
                    if (Routes.LeadPast(servers)) { gate = now; Log.Note("another router"); }
                }
                if (!Routes.Holds(card))
                {
                    // Nothing goes there, the firewall is closed for that card.
                    if (now != null && Routes.OtherTunnel(now, card)) Say("waiting", "vpn");
                    else { Say("waiting", "bridge"); Again(); }
                    continue;
                }
                int listens = Routes.CoreOn(port);
                if (listens == 0) { Say("waiting", "core"); continue; }
                if (listens != core)
                {
                    // The core was started again and has other ports for calls. The bridge never
                    // notices that and sends an open call to the old ones.
                    Say("waiting", "core");
                    if (Again()) core = listens;
                    continue;
                }
                Say("on");
            }
        }
        bool LeadsPast()
        {
            return servers.Where(s => s.AddressFamily == AddressFamily.InterNetwork).All(s =>
            {
                var best = Routes.Best(s);
                return best != null && best.Luid != card;
            });
        }
        bool Again()
        {
            EndBridge();
            if (!Wanted(100)) return false;
            try { if (StartBridge()) { Routes.ForgetNames(); return true; } }
            catch (Win32Exception error) { Log.Note("bridge: " + Plain(error.Message)); }
            EndBridge();
            Wanted(1500);
            return false;
        }

        // MARK: the bridge

        /// bridge/all.json with the port of the core, and the servers instead of the example.
        public static string Settings(string template, int port, IEnumerable<IPAddress> servers, bool six)
        {
            var all = Json.Parse(template);
            var net = all["inbounds"].Items.First()["settings"];
            if (!six)
                foreach (var name in new[] { "gateway", "autoSystemRoutingTable" })
                    net[name] = Json.List(net[name].Items.Where(i => !i.AsText.Contains(":")).ToArray());
            all["outbounds"].Items.First(o => o["tag"].AsText == "kvant")["settings"]["port"] = port;
            all["routing"]["rules"].Items.First()["ip"] = Json.List(servers.Select(s => Json.Text(s.ToString())).ToArray());
            return all.ToString();
        }
        bool StartBridge()
        {
            string file = Path.Combine(Service.State, "all.json");
            File.WriteAllText(file, Settings(File.ReadAllText(Path.Combine(Names.Folder, "all.json")), port, servers, out6 != null));
            string last = "";
            var started = new Helper(Names.BridgeFile, "run -c " + Helper.Quote(file), Service.State);
            started.OnLine = line => last = line;
            bridge = started;
            started.Start();
            for (int n = 0; n < 150 && Wanted(100); n++)
            {
                if (!started.IsRunning) { Log.Note("the bridge has ended: " + Plain(last)); return false; }
                card = Routes.Ours();
                if (card == 0 || !Routes.IsUp(card) || !HasAddress()) continue;
                filter.Open(card);
                if (!Routes.Holds(card)) continue;
                Routes.PutFirst(card);
                return true;
            }
            Log.Note("the card has not come: " + Plain(last));
            return false;
        }
        static bool HasAddress()
        {
            return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Any(i =>
                i.Name == Names.Card && i.GetIPProperties().UnicastAddresses.Any(a => a.Address.ToString() == Own));
        }
        void EndBridge()
        {
            if (bridge == null) return;
            bridge.Kill();
            bridge.WaitForEnd(5000);
            bridge = null;
            // Its card goes a moment later. Windows can remember its name for some seconds more, which
            // disturbs nobody.
            for (int n = 0; n < 100 && Routes.IsUp(Routes.Ours()); n++) Thread.Sleep(50);
            card = 0;
        }
        /// No address and no name of a site gets into the log.
        public static string Plain(string text)
        {
            return Regex.Replace(text ?? "", @"\S*[\w\]][.:][\w\[]\S*", "…");
        }
    }
}
