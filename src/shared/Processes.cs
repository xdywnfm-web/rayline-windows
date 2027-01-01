using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Rayline
{
    /// Every process in it ends together with the one that holds it, however that ends.
    sealed class Job
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateJobObjectW(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [StructLayout(LayoutKind.Sequential)]
        struct Limits
        {
            public long ProcessTime, JobTime;
            public uint Flags;
            public UIntPtr MinWorkingSet, MaxWorkingSet;
            public uint ActiveProcesses;
            public UIntPtr Affinity;
            public uint Priority, Scheduling;
            public ulong Io1, Io2, Io3, Io4, Io5, Io6;
            public UIntPtr ProcessMemory, JobMemory, PeakProcess, PeakJob;
        }
        readonly IntPtr handle;
        public Job()
        {
            handle = CreateJobObjectW(IntPtr.Zero, null);
            // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            var limits = new Limits { Flags = 0x2000 };
            if (handle == IntPtr.Zero || !SetInformationJobObject(handle, 9, ref limits, Marshal.SizeOf(limits)))
                throw new Win32Exception();
        }
        public void Take(Process p)
        {
            if (!AssignProcessToJobObject(handle, p.Handle) && !p.HasExited) throw new Win32Exception();
        }
        static readonly Lazy<Job> mine = new Lazy<Job>(() => new Job());
        /// The one of this program.
        public static Job Mine { get { return mine.Value; } }
    }

    /// Ctrl+Break for a program whose console nobody sees. Everybody at that console hears the key, also
    /// who has sent it, and Windows takes away the protection against it at the moment of joining. So
    /// another process of this program does that and may end by it.
    static class Keys
    {
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int id);
        [DllImport("kernel32.dll")] static extern bool FreeConsole();
        [DllImport("kernel32.dll")] static extern bool GenerateConsoleCtrlEvent(uint what, int group);
        public const string Word = "--break";
        public static void Send(int id)
        {
            FreeConsole();
            if (AttachConsole(id) && GenerateConsoleCtrlEvent(1, 0)) System.Threading.Thread.Sleep(500);
        }
        public static bool Break(int id)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Names.AppFile, Word + " " + id) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Names.Folder })) return p != null;
            }
            catch (Win32Exception) { return false; }
        }
    }

    /// A program without a window that says something, line by line.
    sealed class Helper
    {
        readonly Process process;
        bool over;
        /// Both come on threads of the pool, the lines before the end.
        public Action<string> OnLine;
        public Action<int> OnExit;
        public int Id { get; private set; }

        public Helper(string file, string arguments, string folder)
        {
            process = new Process { StartInfo = Hidden(file, arguments, folder), EnableRaisingEvents = false };
        }
        public static ProcessStartInfo Hidden(string file, string arguments, string folder)
        {
            return new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
        }
        public void Start()
        {
            process.Start();
            Id = process.Id;
            try { Job.Mine.Take(process); }
            catch { Kill(); throw; }
            process.StandardInput.Close();
            process.OutputDataReceived += Line;
            process.ErrorDataReceived += Line;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            System.Threading.Tasks.Task.Run(() =>
            {
                // Without a time it also waits for the last lines.
                process.WaitForExit();
                int code = process.ExitCode;
                over = true;
                if (OnExit != null) OnExit(code);
            });
        }
        void Line(object sender, DataReceivedEventArgs e)
        {
            if (e.Data != null && OnLine != null) OnLine(e.Data);
        }
        public bool IsRunning { get { try { return !over && !process.HasExited; } catch (InvalidOperationException) { return false; } } }
        public void Kill()
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }
        /// As the cross of its window would do, if it had one. The core then ends its connections with FIN,
        /// like a browser and like the app for the Mac. Killed, Windows would send RST for each of them.
        public void Stop(int milliseconds)
        {
            try { if (!process.HasExited && Keys.Break(Id)) process.WaitForExit(milliseconds); } catch (InvalidOperationException) { }
            Kill();
        }
        public void WaitForEnd(int milliseconds)
        {
            try { process.WaitForExit(milliseconds); } catch (InvalidOperationException) { }
        }

        public struct Said { public int Code; public string Out, Error; }
        /// Runs a program to its end. What must stay private goes through `input`, because other
        /// programs can read arguments.
        public static Said Run(string file, string arguments, string folder, string input = null, int seconds = 30)
        {
            using (var p = Process.Start(Hidden(file, arguments, folder)))
            {
                Job.Mine.Take(p);
                var output = p.StandardOutput.ReadToEndAsync();
                var error = p.StandardError.ReadToEndAsync();
                try
                {
                    if (input != null)
                    {
                        var bytes = new UTF8Encoding(false).GetBytes(input);
                        p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    }
                    p.StandardInput.Close();
                }
                // It can end before it has read all of it.
                catch (IOException) { }
                if (!p.WaitForExit(seconds * 1000))
                {
                    try { p.Kill(); } catch (InvalidOperationException) { }
                    return new Said { Code = -1, Out = "", Error = "timeout" };
                }
                return new Said { Code = p.ExitCode, Out = output.Result, Error = error.Result };
            }
        }
        /// One argument, as Windows programs take it apart again.
        public static string Quote(string text)
        {
            var b = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in text)
            {
                if (c == '\\') { slashes++; continue; }
                b.Append('\\', c == '"' ? 2 * slashes + 1 : slashes).Append(c);
                slashes = 0;
            }
            return b.Append('\\', 2 * slashes).Append('"').ToString();
        }
    }
}
