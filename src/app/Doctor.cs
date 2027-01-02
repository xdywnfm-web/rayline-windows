using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.RegularExpressions;

namespace Rayline
{
    /// Why one program does not work while all others do. That is mostly Discord: it is blocked in many
    /// places, so people have tools for it that change its packets, its addresses or the program
    /// itself. Inside of the tunnel all of them do harm.
    static class Doctor
    {
        public enum Cure { None, Restart, AllTraffic, Explain }
        public sealed class Finding
        {
            /// One line below the choice of the way, with one button.
            public string Line, Button;
            public Cure Cure;
            public Issue Issue;
        }
        static readonly string Discord = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Discord");

        static List<Process> Running() { return new[] { "Discord", "DiscordPTB", "DiscordCanary" }.SelectMany(Process.GetProcessesByName).ToList(); }
        /// Since 2026 the voice and the picture have a process of their own.
        static List<int> Parts() { return Running().Concat(Process.GetProcessesByName("discord_media")).Select(p => p.Id).ToList(); }
        public static bool HasDiscord { get { return Running().Count > 0; } }
        /// Somebody is in a voice channel now.
        public static bool IsCalling { get { return Voice.IsCalling(Parts()); } }

        /// What was put there for Discord without this program.
        public static List<string> Fixes()
        {
            var all = new List<string>();
            try
            {
                if (Directory.Exists(Discord) && Directory.GetDirectories(Discord, "app-*").Concat(Directory.GetDirectories(Discord, "phoenix*")).Any(d => new[] { "version.dll", "drover.ini" }.Any(f => File.Exists(Path.Combine(d, f)))))
                    all.Add("Drover внутри Discord");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            int lines = HostsLines();
            if (lines > 0) all.Add("адреса Discord в файле hosts (" + lines + ")");
            foreach (var name in new[] { "zapret", "GoodbyeDPI", "ByeDPI" }) if (Report.Meddlers().Contains(name)) all.Add(name);
            if (!all.Any(a => a == "zapret" || a == "GoodbyeDPI") && IsDiverting()) all.Add("драйвер WinDivert (zapret или GoodbyeDPI)");
            return all;
        }
        static int HostsLines()
        {
            try
            {
                return File.ReadLines(Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts"))
                    .Count(l => Regex.IsMatch(l, @"^\s*[0-9a-f:.]+\s+.*\bdiscord", RegexOptions.IgnoreCase));
            }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }
        static bool IsDiverting()
        {
            try { return ServiceController.GetDevices().Any(d => d.ServiceName.StartsWith("WinDivert", StringComparison.OrdinalIgnoreCase) && d.Status == ServiceControllerStatus.Running); }
            catch (Win32Exception) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        [DllImport("iphlpapi.dll")]
        static extern int GetExtendedTcpTable(IntPtr table, ref int size, bool sorted, int family, int kind, int reserved);
        /// How many open connections of these processes go through the tunnel, and how many do not.
        static void Count(ICollection<int> ids, out int inside, out int past)
        {
            inside = past = 0;
            foreach (bool six in new[] { false, true })
            {
                int size = 0, row = six ? 56 : 24;
                GetExtendedTcpTable(IntPtr.Zero, ref size, false, six ? 23 : 2, 4, 0);
                size += 8192;
                var room = Marshal.AllocHGlobal(size);
                try
                {
                    if (GetExtendedTcpTable(room, ref size, false, six ? 23 : 2, 4, 0) != 0) continue;
                    int count = Marshal.ReadInt32(room);
                    for (int i = 0; i < count; i++)
                    {
                        var at = room + 4 + i * row;
                        int state = Marshal.ReadInt32(at, six ? 48 : 0), id = Marshal.ReadInt32(at, six ? 52 : 20);
                        // MIB_TCP_STATE_ESTAB
                        if (state != 5 || !ids.Contains(id)) continue;
                        var bytes = new byte[six ? 16 : 4];
                        Marshal.Copy(at + (six ? 0 : 4), bytes, 0, bytes.Length);
                        var local = new IPAddress(bytes);
                        if (IPAddress.IsLoopback(local)) continue;
                        string text = local.ToString();
                        if (text == "198.18.0.1" || text.StartsWith("fd6b:7661:6e74:")) inside++; else past++;
                    }
                }
                finally { Marshal.FreeHGlobal(room); }
            }
        }

        static Issue Fixed(List<string> fixes)
        {
            return new Issue("Discord ломает старый обход", "Сервер открывает Discord, но на этом компьютере до него не доходит. Мешает: " + string.Join(", ", fixes) +
                ". С Rayline это не нужно. Закройте или удалите, перезапустите Discord и подключитесь снова.");
        }
        /// Looks a moment after the connection is there. Null if Discord is fine or not running.
        public static Finding Look(Reach reach, int corePort)
        {
            var all = Running();
            if (all.Count == 0) return null;
            if (reach == Reach.Chosen) return null;
            var fixes = Fixes();
            if (reach == Reach.Sites)
                return new Finding { Line = "Звонки Discord в этом режиме идут мимо сервера", Button = "Весь трафик", Cure = Cure.AllTraffic };
            // The same question on both ways: as a program asks it, and straight through the core.
            bool here = Trace.Opens("discord.com", "/api/v9/gateway", 0, 5000) && Trace.Opens("gateway.discord.gg", "/", 0, 5000);
            if (!here)
            {
                bool there = Trace.Opens("discord.com", "/api/v9/gateway", corePort, 6000);
                Log.Note("discord: here " + here + ", at the server " + there + ", fixes " + fixes.Count);
                var issue = !there ? new Issue("Сервер не открывает Discord", "Остальные сайты через него идут, а Discord нет. Скорее всего, он закрыт в стране сервера или у хостера. Поможет сервер в другом месте.")
                    : fixes.Count > 0 ? Fixed(fixes)
                    : new Issue("До Discord не доходит", "Сервер его открывает, но на этом компьютере что-то мешает: антивирус, сетевой экран или старый обход блокировок. Закройте такую программу и подключитесь снова.");
                return new Finding { Line = "Discord не открывается", Button = "Почему", Cure = Cure.Explain, Issue = issue };
            }
            int inside, past;
            Count(Parts(), out inside, out past);
            Log.Note("discord: opens, connections inside " + inside + ", past " + past + ", fixes " + fixes.Count);
            if (fixes.Count > 0 && inside == 0) return new Finding { Line = "Discord не открывается", Button = "Почему", Cure = Cure.Explain, Issue = Fixed(fixes) };
            // It was there before the tunnel and waits for an answer that cannot come any more.
            return inside == 0 ? new Finding { Line = "Discord ещё держится за старое соединение", Button = "Перезапустить", Cure = Cure.Restart } : null;
        }
        /// Only when somebody has pressed the button for it.
        public static bool RestartDiscord()
        {
            try
            {
                var all = Running();
                string name = all.Count == 0 ? "Discord" : all[0].ProcessName, updater = Path.Combine(Path.GetDirectoryName(Discord), name, "Update.exe");
                if (!File.Exists(updater)) return false;
                foreach (var p in all) try { p.Kill(); p.WaitForExit(3000); } catch (InvalidOperationException) { } catch (Win32Exception) { }
                Process.Start(new ProcessStartInfo(updater, "--processStart " + name + ".exe") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(updater) });
                return true;
            }
            catch (Win32Exception) { return false; }
        }
        /// For the report.
        public static string Describe(Reach reach, int corePort)
        {
            int inside, past;
            var all = Running();
            Count(Parts(), out inside, out past);
            return (all.Count > 0 ? "запущен, соединений в туннеле " + inside + ", мимо " + past : "не запущен") +
                ", сайт " + (Trace.Opens("discord.com", "/api/v9/gateway", 0, 5000) ? "открывается" : "не открывается") +
                (corePort > 0 ? ", с сервера " + (Trace.Opens("discord.com", "/api/v9/gateway", corePort, 6000) ? "открывается" : "не открывается") : "") +
                ", старые обходы: " + (Fixes().Count == 0 ? "нет" : string.Join(", ", Fixes()));
        }
    }
}
