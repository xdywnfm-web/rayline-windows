using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;

namespace Rayline
{
    /// Checks of everything that needs neither a window nor the rights of an administrator. The real
    /// kvant.exe takes part in those about profiles.
    static class Tests
    {
        static int failed, count;
        static void Is(object got, object wanted, string what)
        {
            count++;
            if (Equals(got, wanted)) return;
            failed++;
            Console.WriteLine("FAILED " + what + ": " + got + " instead of " + wanted);
        }
        static void Throws(Issue wanted, Action work, string what)
        {
            count++;
            try { work(); } catch (Issue i) { if (i.Is(wanted)) return; Console.WriteLine("FAILED " + what + ": " + i.Title); failed++; return; }
            Console.WriteLine("FAILED " + what + ": no issue");
            failed++;
        }
        [STAThread]
        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            if (args.Contains("--frames")) { Frames(); return 0; }
            if (args.Length == 2 && args[0] == "--picture") { Picture(args[1]); return 0; }
            // --voice PORT: the look after the start. --voice PORT SECONDS: as along with a call.
            if (args.Length > 1 && args[0] == "--voice")
            {
                int port = int.Parse(args[1]);
                if (args.Length == 2) { var l = Voice.Try(port, 4500, System.Threading.CancellationToken.None); Console.WriteLine(l == null ? "nothing" : l + (l.Bad ? ", BAD" : ", good")); return 0; }
                var end = new System.Threading.CancellationTokenSource(int.Parse(args[2]) * 1000);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var line = new Voice.Line();
                bool bad = Voice.Watch(port, end.Token, line);
                Console.WriteLine((bad ? "MOVE after " : "stays for ") + clock.ElapsedMilliseconds / 1000 + " s, " + line);
                return 0;
            }
            // What an older build would be offered now.
            if (args.Length == 1 && args[0] == "--update") { bool reached; var u = Update.Look(0, out reached, 8000, 1); Console.WriteLine(!reached ? "no answer" : u == null ? "none" : "build " + u.Build); return 0; }
            if (args.Length == 1 && args[0] == "--calling") { Console.WriteLine(Doctor.IsCalling ? "a call" : "no call"); return 0; }
            // What the check of Discord sees here. It changes nothing.
            if (args.Length == 2 && args[0] == "--discord")
            {
                int port = int.Parse(args[1]);
                Console.WriteLine(Doctor.Describe(Reach.All, port));
                var f = Doctor.Look(Reach.All, port);
                Console.WriteLine(f == null ? "nothing to say" : f.Line + " | " + f.Button + (f.Issue == null ? "" : " | " + f.Issue.Title + ": " + f.Issue.Hint));
                return 0;
            }
            foreach (var test in typeof(Tests).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Where(m => m.Name.EndsWith("Test")))
                try { test.Invoke(null, null); }
                catch (TargetInvocationException e) { failed++; Console.WriteLine("FAILED " + test.Name + ": " + e.InnerException); }
            Console.WriteLine(count + " checks, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        /// The words of the window, painted into memory. It needs no screen and has no figure.
        static void Picture(string file)
        {
            string home = Path.Combine(Path.GetTempPath(), "rayline-picture-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(home);
            var app = new System.Windows.Application();
            var model = new Model(home, app.Dispatcher);
            var window = new MainWindow(model);
            window.Loaded += async (s, e) =>
            {
                await System.Threading.Tasks.Task.Delay(700);
                var root = (System.Windows.FrameworkElement)window.Content;
                var b = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                b.Render(root);
                var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b));
                using (var f = File.Create(file)) png.Save(f);
                window.MayClose = true;
                window.Close();
            };
            model.Open();
            app.Run(window);
            Directory.Delete(home, true);
        }

        /// How many pictures the figure really shows, in the real window with an empty home.
        static void Frames()
        {
            string home = Path.Combine(Path.GetTempPath(), "rayline-frames-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(home);
            Painter.Warm();
            Move.Quicken();
            var app = new System.Windows.Application();
            var model = new Model(home, app.Dispatcher);
            var window = new MainWindow(model);
            var cloud = (Cloud)typeof(MainWindow).GetField("cloud", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
            Action<string> tell = what =>
            {
                double[] t;
                lock (cloud.Times) { t = cloud.Times.ToArray(); cloud.Times.Clear(); }
                if (t.Length < 3) { Console.WriteLine(what + ": no pictures"); return; }
                var sorted = t.OrderBy(x => x).ToArray();
                Console.WriteLine("{0}: monitor {1} Hz, {2:0} pictures/s, usual gap {3:0.00} ms, 99% below {4:0.00} ms, longest {5:0.0} ms", what, cloud.Refresh,
                    t.Length / t.Sum(), 1000 * sorted[t.Length / 2], 1000 * sorted[t.Length * 99 / 100], 1000 * sorted[t.Length - 1]);
            };
            model.Open();
            window.Loaded += async (s, e) =>
            {
                window.Activate();
                await System.Threading.Tasks.Task.Delay(2500);
                tell("first seconds");
                await System.Threading.Tasks.Task.Delay(2500);
                tell("at rest");
                for (int i = 0; i < 4; i++) { model.Show(i % 2 == 0 ? Pane.Help : Pane.None); await System.Threading.Tasks.Task.Delay(700); }
                tell("panels open and close");
                window.MayClose = true;
                window.Close();
            };
            app.Run(window);
            Directory.Delete(home, true);
        }

        static void JsonTest()
        {
            string text = "{\"b\": 1.50, \"a\": [true, null, \"\\u044f\\n\\\"\\\\\"], \"big\": 12345678901234567890, \"o\": {}}";
            var j = Json.Parse(text);
            Is(j.ToString(), "{\"b\": 1.50, \"a\": [true, null, \"я\\n\\\"\\\\\"], \"big\": 12345678901234567890, \"o\": {}}", "order and numbers stay");
            j["b"] = "x";
            Is(j["b"].AsText, "x", "a field changes in its place");
            Is(j["no"]["way"].IsNull, true, "nothing of nothing");
            foreach (var bad in new[] { "", "{", "{\"a\":1,}", "[1 2]", "{\"a\":1,\"a\":2}", "nul", "\"\\x\"", "1 1", new string('[', 100) })
                Is(Json.TryParse(bad) == null, true, "bad JSON " + bad);
        }
        static void CodeTest()
        {
            Is(Code.Grouped("abcde23456 fghjk"), "ABCDE-23456-FGHJK", "groups");
            Is(Code.Grouped("Код: ABCDE-23456-FGHJK-MNPQR-STUVW, храните"), "ABCDE-23456-FGHJK-MNPQR-STUVW", "out of a message");
            Is(Code.IsComplete("ABCDE 23456 FGHJK MNPQR STUVW"), true, "complete");
            Is(Code.IsCyrillic("ФЫВ"), true, "layout");
        }
        static void PortTest()
        {
            Is(Port.Parts("[2001:db8::1]:443").Key, "2001:db8::1", "host of IPv6");
            Is(Port.Parts("192.0.2.1:8443").Value, "8443", "port");
            Is(Port.Digits("127.0.0.1:1085"), "1085", "digits of an address");
            Is(Port.Digits("127.0.0.1"), "", "an address without a port");
            var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int taken = ((IPEndPoint)l.LocalEndpoint).Port;
            Is(Ports.IsFree(taken), false, "a taken port");
            Is(Ports.Near(taken, new List<int> { taken + 1 }) != taken, true, "another port");
            l.Stop();
        }
        static void LogTest()
        {
            string t = "2027-01-01T21:04:49.520589Z  WARN nothing accepts connections on the port of the server endpoint=1 transport=\"https-h2\" reason=\"port-closed\"";
            Is(CoreRun.Reason(t), "port-closed", "a reason");
            Is(CoreRun.Reason(t.Replace(" WARN ", " INFO ")), null, "no reason");
            Is(Tunnel.Plain("dial tcp 203.0.113.9:443 to secret.example failed"), "dial tcp … to … failed", "no addresses in the log");
        }
        /// Every code of src/fault.rs has its text.
        static void ReasonsTest()
        {
            string file = Path.Combine(Environment.GetEnvironmentVariable("KVANT_SOURCE") ?? "", @"src\fault.rs");
            if (!File.Exists(file)) return;
            string text = File.ReadAllText(file);
            foreach (var code in Issue.Codes) Is(text.Contains("\"" + code + "\""), true, "the core knows " + code);
        }
        static void BridgeTest()
        {
            string home = AppDomain.CurrentDomain.BaseDirectory, all = File.ReadAllText(Path.Combine(home, "all.json"));
            var servers = new[] { IPAddress.Parse("192.0.2.7"), IPAddress.Parse("2001:db8::7") };
            var j = Json.Parse(Tunnel.Settings(all, 1085, servers, false));
            var net = j["inbounds"].Items.First()["settings"];
            Is(net["gateway"].ToString(), "[\"198.18.0.1/30\"]", "no IPv6 without the server");
            Is(net["autoSystemRoutingTable"].ToString(), "[\"0.0.0.0/1\", \"128.0.0.0/1\"]", "no routes of IPv6");
            Is(net["autoSystemWfpBlockLeak"].Count, 2, "the locks of the bridge stay");
            Is(j["outbounds"].Items.First()["settings"]["port"].AsLong(), 1085L, "port of the core");
            Is(j["routing"]["rules"].Items.First()["ip"].ToString(), "[\"192.0.2.7\", \"2001:db8::7\"]", "servers instead of the example");
            Is(Json.Parse(Tunnel.Settings(all, 1085, servers, true))["inbounds"].Items.First()["settings"]["gateway"].Count, 2, "IPv6 with the server");
            var s = Json.Parse(BridgeRun.Settings(File.ReadAllText(Path.Combine(home, "sites.json")), 1091, 1090, 1092));
            Is(s["inbounds"].Items.First()["listen"].AsText, "127.0.0.1", "only this computer");
            Is(s["inbounds"].Items.First()["port"].AsLong(), 1091L, "port of the bridge");
            Is(s["outbounds"].Items.First()["settings"]["port"].AsLong(), 1090L, "port of the core for sites");
        }
        static void NearTest()
        {
            foreach (var a in new[] { "192.168.1.1", "10.9.8.7", "172.31.0.1", "224.0.0.251", "255.255.255.255", "fe80::1", "fd00::1", "127.0.0.1" })
                Is(Filter.IsNear(IPAddress.Parse(a)), true, a + " is at home");
            foreach (var a in new[] { "172.32.0.1", "11.0.0.1", "8.8.8.8", "100.64.0.1", "2606:4700::1", "26.0.0.1" })
                Is(Filter.IsNear(IPAddress.Parse(a)), false, a + " is outside");
        }
        static void DnsTest()
        {
            var q = new byte[] { 1, 2, 0x81, 0x80, 0, 1, 0, 1, 0, 0, 0, 0, 1, (byte)'x', 0, 0, 16, 0, 3 };
            var a = new byte[] { 0xC0, 12, 0, 16, 0, 3, 0, 0, 0, 0, 0, 10, 9 }.Concat(Encoding.ASCII.GetBytes("192.0.2.9")).ToArray();
            Is(Trace.ReadText(q.Concat(a).ToArray(), q.Length), "192.0.2.9", "the address in an answer");
            Is(Trace.ReadText(q.Concat(a.Take(14)).ToArray(), q.Length), null, "half an answer");
        }
        static void UpdateTest()
        {
            string payload = "{\"program\": \"Rayline\", \"build\": 99, \"version\": \"0.9.14\", \"file\": \"RaylineSetup.exe\", \"size\": 22000000, \"sha256\": \"" + new string('a', 64) + "\", \"notes\": [\"x\"]}";
            Func<string, string, string> wrap = (p, s) => { var j = Json.Object(); j["payload"] = p; j["signature"] = s; return j.ToString(); };
            using (var other = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256))
                Is(Update.Read(wrap(payload, Convert.ToBase64String(other.SignData(Encoding.UTF8.GetBytes(payload), System.Security.Cryptography.HashAlgorithmName.SHA256))), 1) == null, true, "signed by somebody else");
            Is(Update.Read(wrap(payload, ""), 1) == null, true, "not signed");
            Is(Update.Read(payload, 1) == null, true, "without an envelope");
            Is(Update.Read("<html>", 1) == null, true, "a page instead");
            // Made by release.ps1, if it was there.
            string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "update.json");
            if (!File.Exists(file)) return;
            string real = File.ReadAllText(file);
            var u = Update.Read(real, 0);
            Is(u != null, true, "our own signature");
            Is(Update.Read(real, u.Build) == null, true, "the same build is no update");
string forged = real.Replace("\\\"build\\\":", "\\\"build\\\":9");
            Is(forged != real, true, "the number was changed");
            Is(Update.Read(forged, 0) == null, true, "one changed number");
        }
        static void QuoteTest()
        {
            Is(Helper.Quote("C:\\a b\\"), "\"C:\\a b\\\\\"", "a folder with a space");
            Is(Helper.Quote("a\"b"), "\"a\\\"b\"", "a quotation mark");
        }

        static void VaultTest()
        {
            string home = Path.Combine(Path.GetTempPath(), "rayline-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(home);
            try
            {
                Func<string, Helper.Said> run = a => Helper.Run(Names.CoreFile, a, home);
                Is(run("init --split --dir pair --profile realtime --server-name 192.0.2.1").Code, 0, "a pair");
                string said = run("share -c pair/client/client.json --out a.rayline").Out;
                string code = System.Text.RegularExpressions.Regex.Match(said, "([0-9A-Z]{5}-){4}[0-9A-Z]{5}").Value;
                string line = run("share -c pair/client/client.json --text").Out;
                string other = System.Text.RegularExpressions.Regex.Match(line, "([0-9A-Z]{5}-){4}[0-9A-Z]{5}").Value;
                line = System.Text.RegularExpressions.Regex.Match(line, @"kvant://share/\S+").Value;
                var vault = new Vault(home, Names.CoreFile);
                var share = File.ReadAllBytes(Path.Combine(home, "a.rayline"));
                bool asked = false;
                try { vault.Add(Path.Combine(home, "a.rayline")); } catch (NeedsCode) { asked = true; }
                Is(asked, true, "asks for the code");
                Throws(Issue.CodeTypo, () => vault.Share(share, "23456-AAAAA-AAAAA-AAAAA-AAAAA"), "a wrong code");
                Throws(Issue.CodeWrong, () => vault.Share(share, other), "the code of another share");
                Throws(Issue.CutLine, () => vault.Share(Encoding.ASCII.GetBytes(line.Substring(0, line.Length - 40)), other), "half a line");
                Throws(Issue.Server, () => vault.Add(Path.Combine(home, @"pair\server\server.json")), "the file of a server");
                Throws(Issue.Missing, () => vault.Add(Path.Combine(home, @"pair\server")), "a folder without a profile");
                var p = vault.Share(share, code);
                Is(p.Name, "Мой сервер", "a name");
                Is(p.Method, "Kvant h2 и h3", "the transports");
                Is(p.Addresses, "IPv4", "the addresses");
                Is(p.HasOnlyAddresses, true, "an address in numbers");
                Is(p.HasOldLook, false, "the look of a new pair");
                Is(vault.Share(share, code).Id, p.Id, "the same profile once more");
                Is(vault.Share(Encoding.ASCII.GetBytes(line), other) != null, true, "a line");
                Is(vault.All().Count, 1, "one profile");

                vault.Prepare(p, 1099, false, false);
                var c = Json.Parse(File.ReadAllText(Path.Combine(vault.Folder(p), "run.json")));
                Is(c["listen"].AsText, "127.0.0.1:1099", "the port of a run");
                Is(Helper.Run(Names.CoreFile, "check -c run.json", vault.Folder(p)).Code, 0, "the core takes it");
                Throws(Issue.EchRequired, () => vault.Prepare(p, 1099, true, false), "only ECH");
                Throws(Issue.Site(2), () => vault.SetSites(p, "bank.example\nне сайт!", false), "a bad line");
                Is(p.Sites, "", "a bad list is not kept");
                vault.SetSites(p, " bank.example \r\n203.0.113.0/24 # офис", true);
                Is(vault.All()[0].SiteCount, 2, "the list is kept");
                Is(vault.All()[0].Past, "Домашняя сеть · Сайты: 2", "the list in words");
                vault.Prepare(p, 1099, false, false);
                Is(Helper.Run(Names.CoreFile, "route list -c run.json bank.example", vault.Folder(p)).Out.Contains("direct"), true, "the site goes past");
                Is(p.HasOtherWay, true, "two transports for sites");
                Is(p.SitesOver, "HTTP/2", "sites as in the file");
                p.OtherWay = true;
                Is(p.SitesOver, "HTTP/3", "sites over the other transport");
                vault.Prepare(p, 1099, false, false);
                Is(Helper.Run(Names.CoreFile, "check -c run.json", vault.Folder(p)).Code, 0, "the core takes the other transport");
                Is(Helper.Run(Names.CoreFile, "route list -c run.json", vault.Folder(p)).Out.Contains("https-h3-datagram, else https-h2 (TCP)"), true, "TCP goes over HTTP/3 first");
                p.OtherWay = false;
                Is(p.CanMoveCalls, true, "calls have another way");
                Is(new Voice.Line { Asked = 90, Lost = 66, Silences = 3 }.Bad, true, "a deaf way");
                Is(new Voice.Line { Asked = 90, Lost = 4, Silences = 1 }.Bad, false, "one pause");
                Is(new Voice.Line { Asked = 90, Lost = 100 }.Bad, false, "no answer says nothing");
                (p.CallsByTcp, p.CallsSince) = (true, DateTime.UtcNow);
                vault.Save(p);
                Is(vault.All()[0].CallsByTcp, true, "calls stay on TCP");
                vault.Prepare(p, 1099, false, false);
                var udp = Json.Parse(File.ReadAllText(Path.Combine(vault.Folder(p), "run.json")))["routes"].Items.First(r => r["network"].AsText == "udp");
                Is(p.Client["endpoints"].Items.First(x => x["name"].AsText == udp["via"].AsText)["transport"].AsText.Contains("h3"), false, "calls over HTTP/2");
                Is(Helper.Run(Names.CoreFile, "check -c run.json", vault.Folder(p)).Code, 0, "the core takes calls over HTTP/2");
                p.CallsByTcp = false;
                // Everything over UDP: a file of `--profile fast`, and one that has no other way at all.
                var was = p.Client;
                Func<string> ways = () =>
                {
                    var now = p.Run(1099, false);
                    File.WriteAllText(Path.Combine(vault.Folder(p), "run.json"), now.ToString());
                    Is(Helper.Run(Names.CoreFile, "check -c run.json", vault.Folder(p)).Code, 0, "the core takes these ways");
                    return string.Join(" ", now["routes"].Items.Select(r => r["network"].AsText + ":" + now["endpoints"].Items.First(x => x["name"].AsText == r["via"].AsText)["transport"].AsText.Substring(6, 2)));
                };
                foreach (bool only in new[] { false, true })
                {
                    var file = Json.Parse(was.ToString());
                    if (only)
                    {
                        file["endpoints"] = Json.List(file["endpoints"].Items.First(x => x["transport"].AsText.StartsWith("https-h3")));
                        file["routes"] = Json.List();
                        file["race_delay_ms"] = 0;
                    }
                    else
                    {
                        var h3 = file["endpoints"].Items.First(x => x["transport"].AsText.StartsWith("https-h3"))["name"];
                        foreach (var r in file["routes"].Items) r["via"] = h3.AsText;
                    }
                    p.Client = file;
                    Is(p.SitesOver, "HTTP/3", "all over UDP");
                    Is(ways(), only ? "" : "tcp:h3 udp:h3", "as the file says");
                    Is(p.LeaveUdp(), true, "it can leave UDP");
                    Is(ways(), "tcp:h2 udp:h2", "nothing over UDP any more");
                    Is(p.NeedsUdp, false, "and calls may stay there");
                    (p.OtherWay, p.CallsByTcp) = (false, false);
                }
                p.Client = was;
                p.Padding = "shield";
                vault.Prepare(p, 1099, false, false);
                Is(File.ReadAllText(Path.Combine(vault.Folder(p), "run.json")).Contains("\"padding\": \"shield\""), true, "the padding of a run");
                vault.Clean(p);
                Is(File.Exists(Path.Combine(vault.Folder(p), "run.json")), false, "nothing is left of a run");
                vault.Rename(p, "Дом");
                Is(vault.All()[0].Name, "Дом", "another name");
                // An update that loses everything, one that takes only the name, and one that does no harm.
                string profiles = Path.Combine(home, "Profiles");
                vault.Save();
                Directory.Delete(profiles, true);
                Is(vault.Recover(), 1, "a lost server comes back");
                Is(vault.All()[0].Name, "Дом", "with its name");
                Is(vault.All()[0].SiteCount, 2, "and with its list");
                vault.Prepare(vault.All()[0], 1099, false, false);
                Is(Directory.Exists(Path.Combine(home, "Spare")), false, "no copy is left");
                vault.Save();
                vault.Rename(p, "Новое имя");
                Is(vault.Recover(), 0, "nothing was lost");
                Is(vault.All()[0].Name, "Новое имя", "a newer name stays");
                vault.Save();
                vault.Recover();
                File.WriteAllText(Path.Combine(vault.Folder(p), "info.json"), "{half");
                Is(vault.All().Count, 1, "a server without its name is still there");
                vault.Prepare(vault.All()[0], 1099, false, false);
                vault.Save(p);
                File.AppendAllText(Path.Combine(vault.Folder(p), "client.json"), " ");
                Throws(Issue.Changed, () => vault.Prepare(p, 1099, false, false), "a changed file");
                vault.Remove(p);
                Is(vault.All().Count, 0, "no profile");
                Is(Directory.GetDirectories(Path.Combine(home, "Profiles")).Length, 0, "nothing is left");

                run("init --split --dir ech --profile ech --connect-ip 192.0.2.1 --ech-public-name public.example");
                var e = vault.Add(Path.Combine(home, @"ech\client"));
                Is(e.EchProblem, null, "a profile with ECH");
                vault.Prepare(e, 1099, true, false);
                Is(Helper.Run(Names.CoreFile, "check -c run.json", vault.Folder(e)).Code, 0, "the core takes it with only ECH");
            }
            finally { Directory.Delete(home, true); }
        }
    }
}
