using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Rayline
{
    static class App
    {
        /// Profiles and settings of this person.
        static string Home { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Names.App); } }
        static string Door { get { return "Rayline.Window." + System.Diagnostics.Process.GetCurrentProcess().SessionId; } }
        const string QuitWord = "\u0001quit";

        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);

        [STAThread]
        static int Main(string[] args)
        {
            int parent;
            if (args.Length == 2 && args[0] == Keys.Word && int.TryParse(args[1], out parent)) { Keys.Send(parent); return 0; }
            string home = Home;
            Directory.CreateDirectory(home);
            if (args.Length == 2 && args[0] == "--guard" && int.TryParse(args[1], out parent)) { SystemProxy.Guard(parent, home); return 0; }
            if (args.Length == 1 && args[0] == "--restore") { SystemProxy.Restore(home); return 0; }
            bool quit = args.Length == 1 && args[0] == "--quit";

            bool first;
            using (var only = new Mutex(true, @"Local\Rayline.App", out first))
            {
                if (!first) { Knock(quit ? QuitWord : args.Length > 0 ? Path.GetFullPath(args[0]) : ""); return 0; }
                if (quit) { SystemProxy.Restore(home); return 0; }
                Log.Open(Path.Combine(home, "log.txt"));
                Log.Note("start, " + Names.Version);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Note("fatal: " + e.ExceptionObject);
                try { Run(home, args); }
                finally { new SystemProxy(home).Release(); }
                GC.KeepAlive(only);
            }
            return 0;
        }
        /// The window is there already. It gets the file and comes to the front.
        static void Knock(string word)
        {
            try
            {
                AllowSetForegroundWindow(-1);
                using (var pipe = new NamedPipeClientStream(".", Door, PipeDirection.Out))
                {
                    pipe.Connect(3000);
                    var bytes = Encoding.UTF8.GetBytes(word + "\n");
                    pipe.Write(bytes, 0, bytes.Length);
                }
            }
            catch (IOException) { }
            catch (System.TimeoutException) { }
            catch (UnauthorizedAccessException) { }
        }
        static void Listen(Dispatcher window, Action<string> hear)
        {
            var who = new PipeSecurity();
            who.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
            while (true)
                try
                {
                    using (var pipe = new NamedPipeServerStream(Door, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None, 4096, 4096, who))
                    {
                        pipe.WaitForConnection();
                        string word = new StreamReader(pipe, Encoding.UTF8).ReadLine();
                        if (word != null) window.BeginInvoke(hear, word);
                    }
                }
                catch (IOException) { Thread.Sleep(500); }
                catch (UnauthorizedAccessException) { Thread.Sleep(5000); }
        }

        static void Run(string home, string[] args)
        {
            Painter.Warm();
            Move.Quicken();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s, e) =>
            {
                // The proxy and the tunnel are worth more than one picture.
                Log.Note("mistake: " + e.Exception.GetType().Name + " " + e.Exception.StackTrace);
                e.Handled = true;
            };
            TaskScheduler.UnobservedTaskException += (s, e) => e.SetObserved();
            var model = new Model(home, app.Dispatcher);
            var window = new MainWindow(model);
            model.Open();
            Tray tray = null;
            try { tray = new Tray(model, window.Front); } catch (Exception e) { Log.Note("no sign at the clock: " + e.GetType().Name); }
            model.OnShow = window.Front;
            model.OnHide = window.Hide;
            model.OnQuit = () =>
            {
                window.MayClose = true;
                if (tray != null) tray.Dispose();
                Log.Note("quit");
                app.Shutdown();
            };
            app.SessionEnding += (s, e) => model.Hurry();
            Microsoft.Win32.SystemEvents.PowerModeChanged += (s, e) =>
            {
                if (e.Mode == Microsoft.Win32.PowerModes.Resume) app.Dispatcher.BeginInvoke(new Action(model.Woke));
            };
            var door = new Thread(() => Listen(app.Dispatcher, word =>
            {
                if (word == QuitWord) { model.Quit(); return; }
                window.Front();
                if (word.Length > 0) model.Receive(new[] { word });
            })) { IsBackground = true };
            door.Start();
            window.Show();
            if (args.Length > 0) app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => model.Receive(new[] { Path.GetFullPath(args[0]) })));
            app.Run();
        }
    }
}
