using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Rayline
{
    /// The proxy in the settings of Windows. What was there before lies in a file for as long as ours
    /// is set, so it comes back after a crash as well. What somebody else has set since then stays.
    sealed class SystemProxy
    {
        [DllImport("wininet.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool InternetSetOptionW(IntPtr session, int option, IntPtr data, int size);
        [DllImport("wininet.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool InternetQueryOptionW(IntPtr session, int option, IntPtr data, ref int size);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);

        /// This computer and the networks at home.
        public const string Near = "localhost;127.*;10.*;172.16.*;172.17.*;172.18.*;172.19.*;172.20.*;172.21.*;" +
            "172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;" +
            "192.168.*;169.254.*;<local>";
        const int Direct = 1, Proxy = 2;

        sealed class Values
        {
            public int Flags;
            public string Server, Bypass, Script;
            /// Windows can write the rest in another way than it was given.
            public bool Is(Values other) { return (Flags & Proxy) == (other.Flags & Proxy) && Server == other.Server; }
            public Json ToJson()
            {
                var j = Json.Object();
                j["flags"] = Flags; j["server"] = Server; j["bypass"] = Bypass; j["script"] = Script;
                return j;
            }
            public static Values From(Json j)
            {
                return new Values { Flags = (int)j["flags"].AsLong(), Server = j["server"].AsText, Bypass = j["bypass"].AsText, Script = j["script"].AsText };
            }
        }

        // INTERNET_PER_CONN_OPTION is a number and 8 bytes, the list of them 32 bytes.
        static Values Read()
        {
            // The flags as a person sees them. An older system does not know that.
            return Ask(10) ?? Ask(1) ?? throw_();
        }
        static Values throw_() { throw new Win32Exception(); }
        static IntPtr List(IntPtr options)
        {
            var list = Marshal.AllocHGlobal(40);
            Marshal.WriteInt64(list, 0, 40);
            Marshal.WriteIntPtr(list, 8, IntPtr.Zero);
            Marshal.WriteInt32(list, 16, 4);
            Marshal.WriteInt32(list, 20, 0);
            Marshal.WriteIntPtr(list, 24, options);
            Marshal.WriteInt64(list, 32, 0);
            Marshal.WriteInt32(list, 0, 32);
            return list;
        }
        static Values Ask(int flags)
        {
            IntPtr options = Marshal.AllocHGlobal(64), list = List(options);
            try
            {
                int[] names = { flags, 2, 3, 4 };
                for (int i = 0; i < 4; i++) { Marshal.WriteInt64(options, 16 * i, names[i]); Marshal.WriteInt64(options, 16 * i + 8, 0); }
                int size = 32;
                if (!InternetQueryOptionW(IntPtr.Zero, 75, list, ref size)) return null;
                return new Values { Flags = Marshal.ReadInt32(options, 8), Server = Take(options, 24), Bypass = Take(options, 40), Script = Take(options, 56) };
            }
            finally { Marshal.FreeHGlobal(list); Marshal.FreeHGlobal(options); }
        }
        static string Take(IntPtr options, int at)
        {
            var p = Marshal.ReadIntPtr(options, at);
            if (p == IntPtr.Zero) return null;
            string text = Marshal.PtrToStringUni(p);
            GlobalFree(p);
            return text.Length == 0 ? null : text;
        }
        static void Write(Values v)
        {
            IntPtr options = Marshal.AllocHGlobal(64), list = List(options);
            var texts = new[] { v.Server, v.Bypass, v.Script };
            var copies = new IntPtr[3];
            try
            {
                Marshal.WriteInt64(options, 0, 1);
                Marshal.WriteInt64(options, 8, v.Flags | Direct);
                for (int i = 0; i < 3; i++)
                {
                    copies[i] = Marshal.StringToHGlobalUni(texts[i] ?? "");
                    Marshal.WriteInt64(options, 16 * (i + 1), i + 2);
                    Marshal.WriteIntPtr(options, 16 * (i + 1) + 8, copies[i]);
                }
                if (!InternetSetOptionW(IntPtr.Zero, 75, list, 32)) throw new Win32Exception();
                // INTERNET_OPTION_SETTINGS_CHANGED and INTERNET_OPTION_REFRESH tell the programs that run.
                InternetSetOptionW(IntPtr.Zero, 39, IntPtr.Zero, 0);
                InternetSetOptionW(IntPtr.Zero, 37, IntPtr.Zero, 0);
            }
            finally
            {
                foreach (var c in copies) Marshal.FreeHGlobal(c);
                Marshal.FreeHGlobal(list);
                Marshal.FreeHGlobal(options);
            }
        }

        // MARK: ours, and what was there before

        readonly string file;
        Process guard;
        public SystemProxy(string home) { file = Path.Combine(home, "system-proxy.json"); }
        const string Once = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";

        /// Only one process at a time changes the setting: the window or its guard.
        T Alone<T>(Func<T> work)
        {
            using (var gate = new Mutex(false, @"Local\Rayline.SystemProxy"))
            {
                try { gate.WaitOne(10000); } catch (AbandonedMutexException) { }
                try { return work(); } finally { try { gate.ReleaseMutex(); } catch (ApplicationException) { } }
            }
        }
        bool Known(out Values before, out Values ours)
        {
            before = ours = null;
            try
            {
                if (!File.Exists(file)) return false;
                var j = Json.TryParse(File.ReadAllText(file));
                if (j == null) return false;
                before = Values.From(j["before"]);
                ours = Values.From(j["ours"]);
                return true;
            }
            catch (IOException) { return false; }
        }
        void Keep(Values before, Values ours)
        {
            var j = Json.Object();
            j["before"] = before.ToJson();
            j["ours"] = ours.ToJson();
            File.WriteAllText(file, j.ToString(), new UTF8Encoding(false));
        }

        /// From now on the programs of this person come to us.
        public void Hold(int port)
        {
            try { Alone(() => { Take(port); return 0; }); }
            catch (Win32Exception) { throw Issue.ProxyRefused; }
            catch (IOException) { throw Issue.ProxyRefused; }
            catch (UnauthorizedAccessException) { throw Issue.ProxyRefused; }
        }
        void Take(int port)
        {
            Values now = Read(), before, last;
            // After a crash it is still the proxy of that time that is set.
            if (Known(out before, out last) && now.Is(last)) { } else before = now;
            var ours = new Values { Flags = Direct | Proxy, Server = "127.0.0.1:" + port, Bypass = Near };
            // First the note, then the guard, and only then the change.
            Keep(before, ours);
            Watch();
            Write(ours);
            now = Read();
            if ((now.Flags & Proxy) == 0 || now.Server == null || !now.Server.Contains("127.0.0.1:" + port))
            {
                // The rules of an administrator, for example.
                Write(before);
                Forget();
                throw new Win32Exception();
            }
            // In its own words, or nobody would find them again.
            if (!now.Is(ours)) Keep(before, now);
        }
        /// Puts back what was there, if nobody has changed it since.
        public bool Release()
        {
            try
            {
                return Alone(() =>
                {
                    Values before, ours;
                    if (!Known(out before, out ours)) return true;
                    if (Read().Is(ours)) Write(before);
                    Forget();
                    return true;
                });
            }
            catch (Win32Exception) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        void Forget()
        {
            File.Delete(file);
            using (var key = Registry.CurrentUser.OpenSubKey(Once, true)) if (key != null) key.DeleteValue(Names.App, false);
        }
        /// Whether Windows sends its programs to us now.
        public bool IsOurs(int port)
        {
            try { var now = Read(); return (now.Flags & Proxy) != 0 && now.Server != null && now.Server.Contains("127.0.0.1:" + port); }
            catch (Win32Exception) { return false; }
        }

        // MARK: when this program is gone

        /// A second small process waits for the end of this one and puts the setting back. After a
        /// power failure Windows itself does that at the next login.
        void Watch()
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Once))
                key.SetValue(Names.App, "\"" + Names.AppFile + "\" --restore");
            if (guard != null && !guard.HasExited) return;
            guard = Process.Start(new ProcessStartInfo(Names.AppFile, "--guard " + Process.GetCurrentProcess().Id)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Names.Folder,
            });
        }
        public static void Guard(int parent, string home)
        {
            try { using (var p = Process.GetProcessById(parent)) p.WaitForExit(); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
            Restore(home);
        }
        public static void Restore(string home)
        {
            var proxy = new SystemProxy(home);
            // The window was opened again meanwhile, and it has put everything back itself.
            for (int i = 0; i < 10 && !proxy.Release(); i++) Thread.Sleep(300);
        }
    }
}
