using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using Microsoft.Win32;

namespace Rayline
{
    /// What somebody has to know who helps from afar. It has no address, no name of a site, no code and
    /// nothing else of a profile but its kind.
    static class Report
    {
        /// Programs that take the network for themselves or look into it, by their processes.
        static readonly Dictionary<string, string> known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "avp", "Kaspersky" }, { "avpui", "Kaspersky" }, { "ekrn", "ESET" }, { "AvastSvc", "Avast" }, { "AVGSvc", "AVG" }, { "dwengine", "Dr.Web" },
            { "dwservice", "Dr.Web" }, { "bdservicehost", "Bitdefender" }, { "vsserv", "Bitdefender" }, { "mbamservice", "Malwarebytes" }, { "360tray", "360" },
            { "NortonSecurity", "Norton" }, { "mfemms", "McAfee" }, { "AdguardSvc", "AdGuard" }, { "AdGuardVpnSvc", "AdGuard VPN" }, { "winws", "zapret" },
            { "winws2", "zapret" }, { "goodbyedpi", "GoodbyeDPI" }, { "ciadpi", "ByeDPI" }, { "warp-svc", "Cloudflare WARP" }, { "mullvad-daemon", "Mullvad" },
            { "tailscaled", "Tailscale" }, { "openvpn", "OpenVPN" }, { "wireguard", "WireGuard" }, { "AmneziaVPN", "Amnezia" }, { "AmneziaVPN-service", "Amnezia" },
            { "Hiddify", "Hiddify" }, { "HiddifyCli", "Hiddify" }, { "Happ", "Happ" }, { "v2rayN", "v2rayN" }, { "sing-box", "sing-box" }, { "mihomo", "Clash" },
            { "verge-mihomo", "Clash Verge" }, { "nekobox_core", "NekoBox" }, { "Throne", "Throne" }, { "RvControlSvc", "Radmin VPN" }, { "hamachi-2", "Hamachi" },
            { "ZeroTier-One", "ZeroTier" }, { "glasswire", "GlassWire" }, { "simplewall", "simplewall" }, { "NetLimiter", "NetLimiter" }, { "nlsvc", "NetLimiter" },
            { "cfp", "Comodo" }, { "ProtonVPN", "Proton VPN" }, { "nordvpn-service", "NordVPN" }, { "urban-vpn-service", "Urban VPN" }, { "OutlineService", "Outline" },
        };

        /// Those that run now and change or check the traffic of others. A VPN that is not connected is not
        /// one of them.
        public static List<string> Meddlers()
        {
            var quiet = new[] { "Cloudflare WARP", "Mullvad", "Tailscale", "OpenVPN", "WireGuard", "Amnezia", "Happ", "Hiddify", "v2rayN", "sing-box", "Clash",
                "Clash Verge", "NekoBox", "Throne", "Radmin VPN", "Hamachi", "ZeroTier", "Proton VPN", "NordVPN", "Urban VPN", "Outline", "AdGuard VPN" };
            try { return Running().Except(quiet).ToList(); } catch (Exception) { return new List<string>(); }
        }
        static List<string> Running()
        {
            return Process.GetProcesses().Select(x => x.ProcessName).Where(known.ContainsKey).Select(x => known[x]).Distinct().OrderBy(x => x).ToList();
        }

        /// What the window knows is read now, the rest on another thread.
        public static Func<string> Of(Model m, string home, int port)
        {
            var p = m.Current;
            var reach = m.Reach;
            var b = new StringBuilder();
            b.AppendLine("Отчёт Rayline " + Names.Version + ", сборка " + Names.Build + ", " + DateTime.Now.ToString("yyyy-MM-dd HH:mm zzz"));
            b.AppendLine("Состояние: " + m.Phase + ", режим " + m.Reach + ", туннель " + (m.Tunnel ?? "нет") + ", на экране «" + m.Headline + "»");
            foreach (var i in new[] { m.Problem, m.Trouble, m.WayProblem }) if (i != null) b.AppendLine("Сообщение: " + i.Title);
            if (p != null)
                b.AppendLine("Профиль: " + p.Transports + ", адрес " + p.Addresses + ", сайты по " + (p.SitesOver ?? "одному пути") + ", исключений " + p.SiteCount +
                    (p.HasDirectRules ? ", есть direct" : "") + ", заполнение " + (p.Padding ?? string.Join("/", p.Paddings)) + (m.WithoutUdp ? ", UDP до сервера не доходит" : ""));
            if (p != null) b.AppendLine("Звонки: " + (!p.CanMoveCalls ? "один путь" : p.CallsByTcp ? "по HTTP/2, так выбрано" : "по HTTP/3") + (m.Calls == null ? "" : ", " + m.Calls));
            return () =>
            {
                Try(b, "Windows", () =>
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                        return k.GetValue("ProductName") + " " + k.GetValue("DisplayVersion") + ", " + k.GetValue("CurrentBuild") + "." + k.GetValue("UBR");
                });
                Try(b, "Служба", () => TunnelClient.IsInstalled ? "есть" : "нет");
                Try(b, "Сеть", () => string.Join("; ", NetworkInterface.GetAllNetworkInterfaces()
                    .Where(i => i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .Select(i => i.Description + " (" + i.NetworkInterfaceType + (i.GetIPProperties().GatewayAddresses.Any() ? ", шлюз" : "") + ")")));
                Try(b, "Вмешиваются в сеть", () =>
                {
                    var found = Running();
                    return found.Count == 0 ? "ничего знакомого" : string.Join(", ", found);
                });
                Try(b, "Как обычно идёт интернет", () => Check(0));
                if (port > 0) Try(b, "Через сервер", () => Check(port));
                Try(b, "Discord", () => Doctor.Describe(reach, port));
                Tail(b, "Журнал окна", Path.Combine(home, "log.txt"));
                Tail(b, "Журнал службы", Path.Combine(Names.Folder, "state", "log.txt"));
                return b.ToString();
            };
        }
        static string Check(int port)
        {
            var watch = Stopwatch.StartNew();
            bool small = Trace.Ask(Trace.One, port, 5000) != null;
            long time = watch.ElapsedMilliseconds;
            bool name = Trace.Ask(Trace.Name, port, 5000) != null;
            return "адрес " + (small ? time + " мс" : "нет ответа") + ", имя " + (name ? "есть" : "нет ответа") + ", страница " + Trace.Weigh(port) +
                (port == 0 ? ", UDP " + (Trace.AskUdp(2000) != null ? "есть" : "нет ответа") : "");
        }
        static void Try(StringBuilder b, string what, Func<string> ask)
        {
            string said;
            try { said = ask(); } catch (Exception e) { said = e.GetType().Name; }
            b.AppendLine(what + ": " + said);
        }
        static void Tail(StringBuilder b, string title, string file)
        {
            b.AppendLine().AppendLine(title + ":");
            try
            {
                using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var lines = new StreamReader(s, Encoding.UTF8).ReadToEnd().Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
                    foreach (var l in lines.Skip(Math.Max(0, lines.Count - 60))) b.AppendLine(l.Length > 240 ? l.Substring(0, 240) + "…" : l);
                }
            }
            catch (Exception e) { b.AppendLine("не читается, " + e.GetType().Name); }
        }
    }
}
