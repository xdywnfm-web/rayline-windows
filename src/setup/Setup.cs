using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;

namespace Rayline
{
    /// Puts Rayline into the folder for programs, with its service, or takes it away again. The same
    /// source makes RaylineSetup.exe, which carries all files, and Uninstall.exe, which has none.
    static class Setup
    {
        static readonly string Place = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Names.App);
        static string App { get { return Path.Combine(Place, "Rayline.exe"); } }
        const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Rayline";
        const string Kind = "Rayline.Profile";
        static Stream Payload { get { return Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"); } }

        [STAThread]
        static int Main(string[] args)
        {
            bool quiet = args.Contains("--quiet"), remove = args.Contains("--uninstall") || Payload == null;
            bool update = args.Contains("--update"), first;
            using (var only = new Mutex(true, @"Global\Rayline.Setup", out first))
            {
                // The one that has loaded this one is about to end.
                if (!first && update) try { first = only.WaitOne(10000); } catch (AbandonedMutexException) { first = true; }
                if (!first) return 2;
                if (quiet)
                    try { if (remove) Remove(args.Contains("--profiles"), (s, d) => { }); else Install(!args.Contains("--no-desktop") && (!IsThere || HasDesktop), (s, d) => { }); return 0; }
                    catch (Exception e) { Note(e); return 1; }
                Painter.Warm();
                Move.Quicken();
                new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }.Run(new SetupWindow(remove, update));
                GC.KeepAlive(only);
                return 0;
            }
        }

        /// Where to look when it did not work.
        public static void Note(Exception e)
        {
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "RaylineSetup.log"), DateTime.Now + " " + e); } catch (Exception) { }
        }

        // MARK: installing

        /// Says what it does and how far it is, 0 to 1.
        public static void Install(bool desktop, Action<string, double> say)
        {
#if PREVIEW
            for (int i = 0; i <= 60; i++) { say(i < 6 ? "Готовим место" : i < 48 ? "Копируем файлы" : "Ставим службу", i / 60.0); Thread.Sleep(45); }
            if (Environment.GetEnvironmentVariable("RAYLINE_FAIL") != null) throw new Exception("Служба не установилась, код 5. Перезагрузите компьютер и попробуйте ещё раз.");
#else
            if (!Environment.Is64BitOperatingSystem) throw new Exception("Rayline работает только в 64-битной Windows 10 и 11.");
            say("Готовим место", 0.02);
            Quiet();
            say("Копируем файлы", 0.10);
            Directory.CreateDirectory(Place);
            using (var zip = new ZipArchive(Payload, ZipArchiveMode.Read))
            {
                double all = zip.Entries.Sum(e => e.Length), done = 0;
                var room = new byte[1 << 18];
                foreach (var entry in zip.Entries)
                {
                    string to = Path.Combine(Place, entry.FullName);
                    // A scanner may still hold the old file.
                    for (int n = 0; ; n++)
                        try
                        {
                            double before = done;
                            using (var from = entry.Open())
                            using (var file = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None))
                                for (int size; (size = from.Read(room, 0, room.Length)) > 0;)
                                {
                                    file.Write(room, 0, size);
                                    before += size;
                                    say("Копируем файлы", 0.10 + 0.70 * before / all);
                                }
                            done = before;
                            break;
                        }
                        catch (IOException) when (n < 20) { Thread.Sleep(300); }
                        catch (UnauthorizedAccessException) when (n < 20) { Thread.Sleep(300); }
                }
            }
            say("Ставим службу", 0.84);
            string service = Path.Combine(Place, "RaylineService.exe");
            if (HasService) Sc("config " + Names.Service + " binPath= \"\\\"" + service + "\\\"\" start= demand", true);
            else Sc("create " + Names.Service + " binPath= \"\\\"" + service + "\\\"\" start= demand DisplayName= \"Rayline\"", true);
            Sc("description " + Names.Service + " \"Направляет весь трафик через Rayline. Работает, только пока он включён.\"", false);
            // Everybody who sits at this computer may start it, and nobody else than before may change it.
            Sc("sdset " + Names.Service + " D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWRPLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)", true);
            // After a crash it starts once more and takes back what it has left.
            Sc("failure " + Names.Service + " reset= 60 actions= restart/1000/restart/5000//", false);
            say("Добавляем значки", 0.92);
            Link(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Rayline.lnk"));
            string link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Rayline.lnk");
            if (desktop) Link(link); else File.Delete(link);
            using (var classes = Registry.LocalMachine.CreateSubKey(@"Software\Classes"))
            {
                using (var k = classes.CreateSubKey(".rayline")) k.SetValue("", Kind);
                using (var k = classes.CreateSubKey(Kind)) k.SetValue("", "Профиль Rayline");
                using (var k = classes.CreateSubKey(Kind + @"\DefaultIcon")) k.SetValue("", "\"" + App + "\",0");
                using (var k = classes.CreateSubKey(Kind + @"\shell\open\command")) k.SetValue("", "\"" + App + "\" \"%1\"");
            }
            using (var k = Registry.LocalMachine.CreateSubKey(Uninstall))
            {
                k.SetValue("DisplayName", "Rayline");
                k.SetValue("DisplayVersion", Names.Version);
                k.SetValue("Publisher", "Rayline");
                k.SetValue("DisplayIcon", App);
                k.SetValue("InstallLocation", Place);
                k.SetValue("UninstallString", "\"" + Path.Combine(Place, "Uninstall.exe") + "\"");
                k.SetValue("QuietUninstallString", "\"" + Path.Combine(Place, "Uninstall.exe") + "\" --quiet");
                k.SetValue("NoModify", 1);
                k.SetValue("NoRepair", 1);
                k.SetValue("EstimatedSize", (int)(new DirectoryInfo(Place).GetFiles().Sum(f => f.Length) / 1024));
            }
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            say("Готово", 1);
#endif
        }
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int what, int flags, IntPtr a, IntPtr b);

        /// The window puts the settings of Windows back itself, if it has the time.
        static void Quiet()
        {
            if (File.Exists(App) && Running("Rayline").Any())
            {
                try { using (var p = Process.Start(new ProcessStartInfo(App, "--quit") { UseShellExecute = false })) p.WaitForExit(5000); } catch (System.ComponentModel.Win32Exception) { }
                for (int n = 0; n < 60 && Running("Rayline").Any(); n++) Thread.Sleep(250);
            }
            if (HasService)
                using (var s = new ServiceController(Names.Service))
                    try
                    {
                        if (s.Status != ServiceControllerStatus.Stopped) { if (s.CanStop) s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(25)); }
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ServiceProcess.TimeoutException) { }
            foreach (var name in new[] { "Rayline", "RaylineService", "kvant", "xray" })
                foreach (var p in Running(name)) try { p.Kill(); p.WaitForExit(5000); } catch (Exception) { }
        }
        /// Only those out of our folder. Another Xray on this computer is none of our business.
        static IEnumerable<Process> Running(string name)
        {
            return Process.GetProcessesByName(name).Where(p =>
            {
                try { return p.MainModule.FileName.StartsWith(Place + "\\", StringComparison.OrdinalIgnoreCase); }
                catch (System.ComponentModel.Win32Exception) { return false; }
                catch (InvalidOperationException) { return false; }
            }).ToList();
        }
        static bool HasService
        {
            get { try { using (var s = new ServiceController(Names.Service)) { var x = s.Status; return true; } } catch (InvalidOperationException) { return false; } }
        }
        static void Sc(string arguments, bool must)
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (var p = Process.Start(info))
            {
                p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (must && p.ExitCode != 0) throw new Exception("Служба не установилась, код " + p.ExitCode + ". Перезагрузите компьютер и попробуйте ещё раз.");
            }
        }
        static void Link(string file)
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(type);
            object link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { file });
            foreach (var v in new[] { new[] { "TargetPath", App }, new[] { "WorkingDirectory", Place }, new[] { "Description", "Rayline" } })
                link.GetType().InvokeMember(v[0], BindingFlags.SetProperty, null, link, new object[] { v[1] });
            link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        }
        /// The Explorer starts it, so the window has no rights of an administrator.
        public static void Open()
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + App + "\"") { UseShellExecute = false });
        }

        // MARK: removing

        public static void Remove(bool profiles, Action<string, double> say)
        {
#if PREVIEW
            for (int i = 0; i <= 40; i++) { say(i < 14 ? "Отключаем Rayline" : "Убираем файлы и службу", i / 40.0); Thread.Sleep(40); }
#else
            say("Отключаем Rayline", 0.05);
            Quiet();
            // Windows may still have the proxy of a run that ended hard.
            if (File.Exists(App)) try { using (var p = Process.Start(new ProcessStartInfo(App, "--restore") { UseShellExecute = false })) p.WaitForExit(8000); } catch (System.ComponentModel.Win32Exception) { }
            say("Убираем файлы и службу", 0.55);
            if (HasService) Sc("delete " + Names.Service, false);
            foreach (var folder in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.CommonDesktopDirectory })
                File.Delete(Path.Combine(Environment.GetFolderPath(folder), "Rayline.lnk"));
            using (var classes = Registry.LocalMachine.OpenSubKey(@"Software\Classes", true))
            {
                using (var k = classes.OpenSubKey(".rayline")) if (k != null && (string)k.GetValue("") == Kind) classes.DeleteSubKeyTree(".rayline", false);
                classes.DeleteSubKeyTree(Kind, false);
            }
            Registry.LocalMachine.DeleteSubKeyTree(Uninstall, false);
            if (profiles)
            {
                string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Names.App);
                try { if (Directory.Exists(home)) Directory.Delete(home, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            string own = Assembly.GetExecutingAssembly().Location;
            if (Directory.Exists(Place))
                foreach (var f in Directory.GetFiles(Place, "*", SearchOption.AllDirectories))
                    if (!string.Equals(f, own, StringComparison.OrdinalIgnoreCase)) try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            // This program lies there as well, so the rest goes a moment after its end.
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"" + Place + "\"")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory });
            say("Готово", 1);
#endif
        }
        public static bool IsThere { get { return File.Exists(App); } }
        public static bool HasDesktop { get { return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Rayline.lnk")); } }
        /// Loads the newest setup and lets it go on. Its folder belongs to administrators, so nobody can
        /// change the file before it runs. False if it has to be this one after all.
        public static bool Hand(Update newer, Action<string, double> say)
        {
            try
            {
                string folder = Path.Combine(Place, "update");
                using (var file = newer.Fetch(folder, 0, far => say("Скачиваем сборку " + newer.Build, far), CancellationToken.None))
                    Process.Start(new ProcessStartInfo(file.Name, "--update") { UseShellExecute = false, WorkingDirectory = folder }).Dispose();
                return true;
            }
            catch (Exception e) { Note(e); return false; }
        }
    }

    /// The same figure as in Rayline itself. Its ring opens as far as the work has come.
    sealed class SetupWindow : Window
    {
        enum Stage { Ask, Work, Done, Failed }
        readonly bool remove;
        readonly Cloud cloud = new Cloud();
        readonly Grid root = new Grid { Background = Ink.Night };
        readonly Canvas space = new Canvas();
        readonly StackPanel column;
        readonly TextBlock title, text, percent;
        readonly Plate hub, go;
        readonly CheckBox option;
        readonly FrameworkElement choice;
        Stage stage;
        double done;
        const double Wide = 760, High = 560, Unit = 92, Hub = 40;
        static readonly Point Middle = new Point(Wide / 2, 206);

        /// Started by Rayline itself or by an older setup: everything was asked already.
        readonly bool update;
        Update newer;
        public SetupWindow(bool remove, bool update)
        {
            this.remove = remove;
            this.update = update;
            Title = remove ? "Удаление Rayline" : "Установка Rayline";
            Width = Wide;
            Height = High;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ink.Night;
            Foreground = Ink.White;
            FontFamily = Ink.Text;
            FontSize = 14;
            UseLayoutRounding = true;
            Resources.MergedDictionaries.Add(Ink.Look);
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 28, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false });
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(Assembly.GetExecutingAssembly().GetManifestResourceStream("rayline.ico"));

            var logo = Make.Row(9, Drops.Picture(24), Make.Word(Names.App, 15, FontWeights.SemiBold, Ink.White));
            logo.HorizontalAlignment = HorizontalAlignment.Left;
            logo.VerticalAlignment = VerticalAlignment.Top;
            logo.Margin = new Thickness(28, 26, 0, 0);
            var version = Make.Word(Names.Version, 12.5, FontWeights.Normal, Ink.Grey);
            version.HorizontalAlignment = HorizontalAlignment.Right;
            version.VerticalAlignment = VerticalAlignment.Bottom;
            version.Margin = new Thickness(0, 0, 28, 20);

            hub = new Plate("Nucleus", null, Go, null, "hub") { Width = 2 * Hub, Height = 2 * Hub };
            AutomationProperties.SetName(hub, remove ? "Удалить" : "Установить");
            hub.Draw(cloud);
            Canvas.SetLeft(hub, Middle.X - Hub);
            Canvas.SetTop(hub, Middle.Y - Hub);
            space.Children.Add(hub);

            title = Make.Word("", 30, FontWeights.SemiBold, Ink.White);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            AutomationProperties.SetAutomationId(title, "headline");
            text = Make.Lines("", 14, null, Ink.Grey);
            text.TextAlignment = TextAlignment.Center;
            text.Margin = new Thickness(0, 7, 0, 0);
            percent = Make.Word("", 15, FontWeights.Medium, Ink.Light);
            percent.HorizontalAlignment = HorizontalAlignment.Center;
            percent.Margin = new Thickness(0, 8, 0, 0);
            option = new CheckBox { Style = Ink.Style("Flip"), IsChecked = !remove && (!Setup.IsThere || Setup.HasDesktop) };
            string asks = remove ? "Удалить и сохранённые профили" : "Ярлык на рабочем столе";
            AutomationProperties.SetAutomationId(option, "option");
            AutomationProperties.SetName(option, asks);
            var words = Make.Word(asks, 13.5, FontWeights.Normal, Ink.White);
            words.MouseLeftButtonUp += (s, e) => option.IsChecked = option.IsChecked != true;
            words.Cursor = System.Windows.Input.Cursors.Hand;
            choice = Make.Row(10, option, words);
            choice.HorizontalAlignment = HorizontalAlignment.Center;
            choice.Margin = new Thickness(0, 14, 0, 0);
            go = new Plate("Bright", Make.Word("", 15, FontWeights.SemiBold), Go, null, "go") { Width = 230, Height = 44, Radius = new CornerRadius(22), Margin = new Thickness(0, 18, 0, 0), IsDefault = true, HorizontalAlignment = HorizontalAlignment.Center };
            column = new StackPanel { Width = 460, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 372, 0, 0) };
            foreach (var e in new UIElement[] { title, text, percent, choice, go }) column.Children.Add(e);

            var caption = Make.Row(0, Caption(Glyph.Minimize, "Свернуть", () => WindowState = WindowState.Minimized), Caption(Glyph.Cross, "Закрыть", Close));
            caption.HorizontalAlignment = HorizontalAlignment.Right;
            caption.VerticalAlignment = VerticalAlignment.Top;
            foreach (var e in new UIElement[] { space, column, logo, version, caption }) root.Children.Add(e);
            Content = root;

            root.MouseLeftButtonDown += (s, e) => { try { DragMove(); } catch (InvalidOperationException) { } };
            root.MouseMove += (s, e) => cloud.Point(e.GetPosition(root));
            root.MouseLeave += (s, e) => cloud.PointerGone();
            root.SizeChanged += (s, e) => Draw();
            DpiChanged += (s, e) => Dispatcher.BeginInvoke(new Action(Draw));
            StateChanged += (s, e) => Seen();
            IsVisibleChanged += (s, e) => Seen();
            Activated += (s, e) => Seen();
            Deactivated += (s, e) => Seen();
            Closing += (s, e) => e.Cancel = stage == Stage.Work;
            Closed += (s, e) => cloud.Stop();
            SourceInitialized += (s, e) =>
            {
                var handle = new WindowInteropHelper(this).Handle;
                int yes = 1, round = 2, colour = 0x070204;
                DwmSetWindowAttribute(handle, 20, ref yes, 4);
                DwmSetWindowAttribute(handle, 33, ref round, 4);
                DwmSetWindowAttribute(handle, 34, ref colour, 4);
                cloud.Start(handle);
            };
            Turn(Stage.Ask, null);
            if (update) Loaded += (s, e) => Go();
            else if (!remove) Loaded += async (s, e) =>
            {
                // An old setup from a chat installs the newest build as well.
                bool reached;
                newer = await Task.Run(() => Update.Look(0, out reached, 5000));
                if (newer != null && stage == Stage.Ask) text.Text = "Вышла сборка " + newer.Build + ", установим сразу её.";
            };
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int kind, ref int value, int size);
        static Plate Caption(string glyph, string name, Action act)
        {
            var p = new Plate("Caption", Make.Sign(glyph, 10), act, name) { Width = 44, Height = 28 };
            WindowChrome.SetIsHitTestVisibleInChrome(p, true);
            return p;
        }
        void Seen() { cloud.See(IsVisible && WindowState != WindowState.Minimized, IsActive); }
        void Draw()
        {
            var size = new Size(root.ActualWidth, root.ActualHeight);
            if (size.Width < 40) return;
            // Installing opens the ring, removing closes it.
            double open = remove ? 1 - done : done;
            cloud.Show(new Pose
            {
                Scene = stage == Stage.Failed ? Scene.Torn : stage == Stage.Work ? Scene.Sweep : stage == Stage.Done != remove ? Scene.Wave : Scene.Calm,
                Bloom = stage == Stage.Work ? 0.10 + 0.85 * open : -1,
                Centre = Middle, Radius = Unit, Limit = new Point(size.Width + 60, 372), Hub = Hub,
                Bright = stage == Stage.Ask, Busy = stage == Stage.Work, Progress = stage == Stage.Work ? done : -1,
                Mark = stage == Stage.Done ? Mark.Check : stage == Stage.Failed || remove ? Mark.Cross : Mark.Arrow,
            }, size, new Point(), VisualTreeHelper.GetDpi(this).DpiScaleX);
        }
        static void See(UIElement e, bool yes) { e.Visibility = yes ? Visibility.Visible : Visibility.Collapsed; }
        void Turn(Stage now, string problem)
        {
            stage = now;
            if (now != Stage.Work) done = 0;
            bool again = Setup.IsThere;
            switch (now)
            {
                case Stage.Ask:
                    Write(remove ? "Удалить Rayline?" : again ? "Обновить Rayline" : "Установить Rayline",
                        remove ? "Соединение закроется, прежние настройки Windows вернутся." : again ? "Профили и настройки останутся на месте." : "Ваш сервер для всего трафика компьютера или только для сайтов.",
                        remove ? "Удалить" : again ? "Обновить" : "Установить");
                    break;
                case Stage.Work: Write(remove ? "Удаляем…" : "Устанавливаем…", "", ""); break;
                case Stage.Done:
                    Write(remove ? "Rayline удалён" : "Готово", remove ? "Интернет работает как раньше." : "Откройте Rayline и перетащите в окно файл .rayline.", remove ? "Закрыть" : "Открыть Rayline");
                    break;
                default: Write("Не получилось", problem, "Попробовать ещё раз"); break;
            }
            title.Foreground = now == Stage.Failed ? Ink.Signal : Ink.White;
            See(choice, now == Stage.Ask);
            See(percent, now == Stage.Work);
            See(go, now != Stage.Work);
            hub.IsEnabled = now != Stage.Work;
            percent.Text = "";
            Move.Fade(column, 1, 280);
            Move.Slide(column, 0, 8, 0, 0, 340);
            Draw();
        }
        void Write(string a, string b, string c)
        {
            column.Opacity = 0;
            title.Text = a;
            text.Text = b;
            ((TextBlock)go.Content).Text = c;
            AutomationProperties.SetName(go, c.Length == 0 ? " " : c);
        }
        async void Go()
        {
            if (stage == Stage.Work) return;
            if (stage == Stage.Done) { if (!remove) Setup.Open(); Close(); return; }
            bool yes = option.IsChecked == true, again = Setup.IsThere;
            Turn(Stage.Work, null);
            if (again && !remove) title.Text = "Обновляем…";
            Action<string, double> say = (what, far) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (stage != Stage.Work) return;
                done = far;
                text.Text = what;
                percent.Text = (int)Math.Round(100 * far) + " %";
                Draw();
            }));
            try
            {
                if (newer != null)
                {
                    var found = newer;
                    newer = null;
                    if (await Task.Run(() => Setup.Hand(found, say))) { stage = Stage.Done; Close(); return; }
                }
                await Task.Run(() => { if (remove) Setup.Remove(yes, say); else Setup.Install(yes, say); });
                // The last of it is worth a look.
                await Task.Delay(350);
                Turn(Stage.Done, null);
                if (!update) return;
                title.Text = again ? "Rayline обновлён" : "Rayline установлен";
                text.Text = "Сборка " + Names.Build;
                await Task.Delay(1100);
                if (stage == Stage.Done) Go();
            }
            catch (Exception e)
            {
                Setup.Note(e);
                Turn(Stage.Failed, e.Message);
            }
        }
    }
}
