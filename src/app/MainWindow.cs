using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Shell;

namespace Rayline
{
    /// All on one axis: the figure with the button, the state, the server, and what goes through it.
    public sealed class MainWindow : Window
    {
        readonly Model m;
        readonly Cloud cloud = new Cloud();
        readonly Sheet sheet = new Sheet();
        readonly Panels panels;
        readonly Grid root = new Grid { Background = Ink.Night };
        readonly Border veil = new Border { Background = Brushes.Transparent };
        readonly Border drop;
        readonly Plate action, server, sites, details, address, paste;
        readonly TextBlock headline, name, time, notice, advice, empty, wayNote, activity, speed, down, up;
        readonly StackPanel nav, state, line, way, below, left, right, private_;
        readonly Ellipse dot;
        readonly Ways ways;
        readonly Spark spark = new Spark();
        readonly Plate more, fresh;
        bool dropping;

        internal MainWindow(Model model)
        {
            m = model;
            Title = Names.App;
            Width = 936;
            Height = 624;
            MinWidth = 756;
            MinHeight = 504;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ink.Night;
            Foreground = Ink.White;
            FontFamily = Ink.Text;
            FontSize = 14;
            UseLayoutRounding = true;
            AllowDrop = true;
            Resources.MergedDictionaries.Add(Ink.Look);
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 28, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false });
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("rayline.ico"));

            // MARK: the main screen
            var logo = Make.Row(9, Drops.Picture(24), Make.Word(Names.App, 15, FontWeights.SemiBold, Ink.White));
            sheet.Add(logo, 0, 0.5, g => new Point(g.Edge + 6, g.Y(42, 52)));
            // A word is enough once the offer was put off.
            fresh = new Plate("Plain", Make.Row(7, new Ellipse { Width = 7, Height = 7, Fill = Ink.Light }, Make.Word("Обновить", 12.5, FontWeights.Medium, Ink.Light)), () => m.Show(Pane.Update), "Вышла новая сборка", "update")
            { Height = 28, Padding = new Thickness(11, 0, 12, 0), Radius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(38, 124, 58, 237)) };
            AutomationProperties.SetName(fresh, "Обновить");
            WindowChrome.SetIsHitTestVisibleInChrome(fresh, true);
            sheet.Add(fresh, 0, 0.5, g => new Point(g.Edge + 6 + 104, g.Y(42, 52)));
            nav = new StackPanel { Orientation = Orientation.Horizontal };
            nav.Children.Add(Tab("Профили", "Список профилей  Ctrl+P", "profiles", () => m.Show(Pane.Profiles)));
            nav.Children.Add(sites = Tab("Исключения", "Сайты, которые идут мимо сервера", "sites", () => m.Show(Pane.Sites)));
            nav.Children.Add(details = Tab("Параметры", "Параметры и статистика  Ctrl+I", "details", () => m.Show(Pane.Details)));
            nav.Children.Add(Tab("Помощь", "Как подключить программы  F1", "help", () => m.Show(Pane.Help)));
            sheet.Add(nav, 1, 0.5, g => new Point(g.Size.Width - g.Edge + 4, g.Y(42, 52)));

            action = new Plate("Nucleus", null, m.Toggle, null, "main-action");
            action.Draw(cloud);
            sheet.Add(action, 0.5, 0.5, g => m.Advice != null ? g.Above : g.Core);

            headline = Make.Word("", 32, FontWeights.SemiBold, Ink.White);
            headline.TextAlignment = TextAlignment.Center;
            AutomationProperties.SetAutomationId(headline, "headline");
            name = Make.Word("", 15.5, FontWeights.Medium, Ink.Light);
            name.MaxWidth = 300;
            server = new Plate("Plain", Make.Row(6, name, Make.Sign(Glyph.Down, 10, Ink.Light)), () => m.Show(Pane.Profiles), "Выбрать профиль") { Padding = new Thickness(7, 3, 7, 3), Radius = new CornerRadius(7) };
            dot = new Ellipse { Width = 3, Height = 3, Fill = Ink.Violet };
            time = Make.Word("", 15.5, FontWeights.Normal, Ink.Grey);
            line = Make.Row(5, server, dot, time);
            time.Margin = new Thickness(9, 0, 0, 0);
            line.HorizontalAlignment = HorizontalAlignment.Center;
            notice = Make.Word("", 14, FontWeights.Medium, Ink.White);
            notice.HorizontalAlignment = HorizontalAlignment.Center;
            notice.Margin = new Thickness(0, 4, 0, 3);
            advice = Make.Lines("", 13, null, Ink.White);
            advice.TextAlignment = TextAlignment.Center;
            AutomationProperties.SetAutomationId(advice, "advice");
            empty = Make.Lines("Перетащите сюда файл .rayline", 14, null, Ink.Grey);
            empty.TextAlignment = TextAlignment.Center;
            state = new StackPanel();
            foreach (var e in new UIElement[] { headline, line, notice, advice, empty }) state.Children.Add(e);
            sheet.Add(state, 0.5, 0, g => new Point(g.Size.Width / 2, m.Advice != null ? g.WordsBelowIt + g.Mix(2, 4) : g.Words - g.Mix(2, 2)), g => g.Mix(420, 480));

            ways = new Ways(new[] { "Весь трафик", "Только сайты", "Вручную" }, "way", i => m.Choose((Reach)i)) { HorizontalAlignment = HorizontalAlignment.Center };
            wayNote = Make.Word("", 12.5, FontWeights.Normal, Ink.Grey);
            address = new Plate("Plain", Make.Row(7, Make.Word("", 13, FontWeights.Medium), Make.Sign(Glyph.Copy, 12, Ink.Light)), m.CopyAddress, "Скопировать адрес прокси", "address") { Padding = new Thickness(6, 4, 6, 4), Radius = new CornerRadius(6) };
            more = new Plate("Plain", Make.Word("Подробнее", 12.5, FontWeights.Medium, Ink.Light), () => { if (m.Running && m.Concern == null && m.Found != null) m.CureDiscord(); else m.Show(m.Reach == Reach.Chosen ? Pane.Help : Pane.Ways); }, null, "more") { Padding = new Thickness(5, 4, 5, 4), Radius = new CornerRadius(6) };
            below = Make.Row(3, wayNote, address, more);
            below.HorizontalAlignment = HorizontalAlignment.Center;
            paste = new Plate("Side", Make.Row(8, Make.Sign(Glyph.Paste, 14, Ink.Light), Make.Word("Вставить строку kvant://", 13.5, FontWeights.Medium)), m.Paste, "Профиль из буфера обмена  Ctrl+V", "paste")
            { Height = 38, Padding = new Thickness(16, 0, 16, 0), Radius = new CornerRadius(19), HorizontalAlignment = HorizontalAlignment.Center };
            private_ = Make.Row(7, Make.Sign(Glyph.Lock, 12, Ink.Grey), Make.Word("Профили хранятся на этом компьютере", 12.5, FontWeights.Normal, Ink.Grey));
            private_.HorizontalAlignment = HorizontalAlignment.Center;
            way = new StackPanel();
            foreach (var e in new UIElement[] { ways, paste, below, private_ }) way.Children.Add(e);
            below.Margin = new Thickness(0, 7, 0, 0);
            private_.Margin = new Thickness(0, 11, 0, 0);
            sheet.Add(way, 0.5, 0, g => new Point(g.Size.Width / 2, g.Y(409, 520)), g => g.Mix(500, 560));

            activity = Make.Word("", 11.5, FontWeights.Normal, Ink.Grey);
            speed = Make.Word("", 20, FontWeights.Medium, Ink.White);
            left = new StackPanel();
            speed.Margin = new Thickness(0, 2, 0, 4);
            spark.Width = 132;
            spark.Height = 18;
            spark.HorizontalAlignment = HorizontalAlignment.Left;
            foreach (var e in new UIElement[] { activity, speed, spark }) left.Children.Add(e);
            sheet.Add(left, 0, 1, g => new Point(g.Edge + 8, g.Y(478, 592)), g => 160);
            right = new StackPanel();
            right.Children.Add(Total("Получено", out down));
            right.Children.Add(Total("Отправлено", out up));
            sheet.Add(right, 1, 1, g => new Point(g.Size.Width - g.Edge - 8, g.Y(478, 592)));

            // MARK: what lies on it
            panels = new Panels(m);
            drop = new Border { Margin = new Thickness(30), CornerRadius = new CornerRadius(10), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            var frame = new Grid();
            frame.Children.Add(new Rectangle { Stroke = Ink.Light, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 6, 5 }, RadiusX = 10, RadiusY = 10 });
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Width = 380, Margin = new Thickness(0, 0, 20, 0) };
            words.Children.Add(new ContentControl { Content = Make.Sign(Glyph.Drop, 30, Ink.Light), HorizontalAlignment = HorizontalAlignment.Left, Focusable = false });
            var big = Make.Lines("Отпустите, чтобы добавить профиль", 26, FontWeights.Bold, Ink.White);
            big.Margin = new Thickness(0, 14, 0, 14);
            words.Children.Add(big);
            words.Children.Add(Make.Lines("Rayline проверит файлы без подключения.", 15, null, Ink.Light));
            frame.Children.Add(words);
            drop.Child = frame;

            var caption = Make.Row(0,
                Caption(Glyph.Minimize, "Свернуть", () => WindowState = WindowState.Minimized, "minimize"),
                Caption(Glyph.Cross, "Закрыть", Close, "close"));
            caption.HorizontalAlignment = HorizontalAlignment.Right;
            caption.VerticalAlignment = VerticalAlignment.Top;
            foreach (UIElement e in new UIElement[] { veil, sheet, panels, drop, caption }) root.Children.Add(e);
            Content = root;
            root.SizeChanged += (s, e) => Refresh();
            // A click beside the panel closes it, as Esc does.
            veil.MouseLeftButtonUp += (s, e) => m.Dismiss();
            root.MouseLeftButtonDown += (s, e) => { if (e.Source == sheet || e.Source == root) try { DragMove(); } catch (InvalidOperationException) { } };
            sheet.Background = null;
            root.MouseMove += (s, e) => cloud.Point(e.GetPosition(root));
            root.MouseLeave += (s, e) => cloud.PointerGone();
            m.Changed += Refresh;
            m.OnBeat = cloud.Beat;
            PreviewKeyDown += Keys;
            DragEnter += Dragged;
            DragOver += Dragged;
            DragLeave += (s, e) => { dropping = false; Refresh(); };
            Drop += (s, e) =>
            {
                dropping = false;
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) m.Receive(files);
                Refresh();
            };
            StateChanged += (s, e) => { root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0); Seen(); Refresh(); };
            IsVisibleChanged += (s, e) => Seen();
            Activated += (s, e) => Seen();
            Deactivated += (s, e) => Seen();
            DpiChanged += (s, e) => Dispatcher.BeginInvoke(new Action(Refresh));
            Closed += (s, e) => cloud.Stop();
            SourceInitialized += (s, e) =>
            {
                var handle = new WindowInteropHelper(this).Handle;
                int yes = 1, round = 2, colour = 0x070204;
                // A dark frame, and on Windows 11 round corners. An older system refuses that.
                DwmSetWindowAttribute(handle, 20, ref yes, 4);
                DwmSetWindowAttribute(handle, 33, ref round, 4);
                DwmSetWindowAttribute(handle, 34, ref colour, 4);
                cloud.Start(handle);
            };
            Refresh();
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int kind, ref int value, int size);

        static Plate Caption(string glyph, string name, Action act, string id)
        {
            var p = new Plate("Caption", Make.Sign(glyph, 10), act, name, id) { Width = 44, Height = 28 };
            WindowChrome.SetIsHitTestVisibleInChrome(p, true);
            return p;
        }
        static Plate Tab(string word, string help, string id, Action act)
        {
            var p = new Plate("Plain", Make.Word(word, 13, FontWeights.Medium), act, help, id) { Height = 32, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(1, 0, 1, 0) };
            AutomationProperties.SetName(p, word);
            WindowChrome.SetIsHitTestVisibleInChrome(p, true);
            return p;
        }
        static FrameworkElement Total(string word, out TextBlock value)
        {
            value = Make.Word("", 14, FontWeights.Medium, Ink.White);
            var row = Make.Row(8, Make.Word(word, 11.5, FontWeights.Normal, Ink.Grey), value);
            row.HorizontalAlignment = HorizontalAlignment.Right;
            row.Margin = new Thickness(0, 5, 0, 0);
            return row;
        }

        static void See(UIElement e, bool yes) { e.Visibility = yes ? Visibility.Visible : Visibility.Collapsed; }
        void Seen() { cloud.See(IsVisible && WindowState != WindowState.Minimized, IsActive); }
        bool was;
        int turn;
        /// The words of the main screen and the panel change places. The figure with the button does not
        /// go away meanwhile: it moves from one place to the other.
        void Cross(bool covered, Plan g)
        {
            int mine = ++turn;
            sheet.IsHitTestVisible = !covered;
            panels.IsHitTestVisible = covered;
            if (covered)
            {
                See(panels, true);
                panels.Opacity = 0;
                Move.Fade(panels, 1, 240, 60);
                Move.Slide(panels, 22, 0, 0, 0, 340, 60);
                Move.Fade(sheet, 0, 110, 0, () => { if (mine == turn) See(sheet, false); });
                return;
            }
            See(sheet, true);
            Move.Fade(sheet, 1, 260, 110);
            Move.Slide(sheet, 0, 7, 0, 0, 320, 110);
            Move.Slide(panels, 0, 0, 16, 0, 160);
            // What was open stays until it is out of sight.
            Move.Fade(panels, 0, 130, 0, () => { if (mine == turn) { See(panels, false); panels.Show(new Plan(new Size(root.ActualWidth, root.ActualHeight))); } });
        }
        Pose Pose(Size size, Plan g, bool covered, bool talk)
        {
            bool open = !(covered || dropping);
            talk &= open;
            var centre = open ? talk ? g.Above : g.Core : g.Aside;
            bool busy = m.Importing || m.Renewing || m.Loading >= 0 || m.Phase == Phase.Starting || m.Phase == Phase.Stopping || m.Phase == Phase.Restarting;
            return new Pose
            {
                Scene = m.Scene, Centre = centre, Limit = open ? new Point(size.Width + 60, talk ? g.WordsBelowIt : g.Words) : g.Beside,
                Radius = g.Unit * (open ? talk ? 0.83 : 1 : 0.92), Dim = dropping || m.Problem == null && covered, Bloom = -1,
                Hub = g.Mix(74, 94) / 2 * (open ? talk ? 0.86 : 1 : 0.92), Busy = busy, Bright = !busy && !m.Active,
                Mark = m.Loading >= 0 ? Mark.Arrow : m.Current == null ? Mark.Plus : Mark.Power, Progress = m.Loading,
            };
        }

        void Refresh()
        {
            var size = new Size(root.ActualWidth, root.ActualHeight);
            if (size.Width < 40) return;
            var g = new Plan(size);
            bool covered = panels.IsNeeded, talk = m.Advice != null;
            // It makes room for a panel. A message about trouble has it beside itself, as bright as ever.
            cloud.Show(Pose(size, g, covered, talk), size, new Point(root.Margin.Left, root.Margin.Top), VisualTreeHelper.GetDpi(this).DpiScaleX);
            See(veil, covered);
            See(drop, dropping);
            if (covered) panels.Show(g);
            if (covered != was) Cross(covered, g);
            was = covered;
            sheet.Visibility = dropping ? Visibility.Hidden : sheet.Visibility == Visibility.Hidden ? Visibility.Visible : sheet.Visibility;
            panels.Visibility = dropping ? Visibility.Hidden : panels.Visibility == Visibility.Hidden ? Visibility.Visible : panels.Visibility;
            if (covered) return;

            var p = m.Current;
            See(fresh, m.Newer != null);
            See(sites, p != null);
            See(details, p != null);
            nav.IsEnabled = !m.Importing;
            double d = Math.Round(g.Mix(74, 94) * (talk ? 0.86 : 1));
            action.Width = action.Height = d;
            action.IsEnabled = m.CanToggle;
            string title = p == null ? "Выбрать файл" : m.Active || m.Phase == Phase.Starting ? "Отключить" : m.EchBlock != null ? "Показать причину" : "Подключить";
            action.ToolTip = title + "  Ctrl+Enter";
            AutomationProperties.SetName(action, title);

            if (headline.Text != m.Headline)
            {
                // One word turns into the other, it does not jump.
                if (headline.Text.Length > 0 && !Move.IsQuiet) { headline.Opacity = 0.15; Move.Fade(headline, 1, 260); }
                headline.Text = m.Headline;
            }
            headline.FontSize = g.Mix(26, 32) * (m.Headline.Length > 24 ? 0.82 : 1);
            headline.Foreground = m.Concern != null || m.Phase == Phase.Off && m.EchBlock != null ? Ink.Signal : Ink.White;
            See(notice, m.Notice != null);
            notice.Text = m.Notice ?? "";
            See(advice, m.Notice == null && talk);
            advice.Text = m.Advice ?? "";
            See(empty, m.Notice == null && p == null);
            See(line, m.Notice == null && !talk && p != null);
            if (p != null) name.Text = p.Name;
            See(dot, m.Running);
            See(time, m.Running);
            if (m.Running)
            {
                var t = DateTime.UtcNow - m.Started;
                time.Text = string.Format("{0:00}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds);
            }

            See(ways, p != null);
            See(below, p != null);
            See(paste, p == null);
            See(private_, p == null);
            paste.IsEnabled = !m.Importing;
            ways.Show((int)m.Reach, g.Mix(12.5, 13.5), Math.Round(g.Mix(34, 38)), Move.IsQuiet);
            ways.IsEnabled = m.Free || m.Active;
            var found = m.Running && m.Concern == null ? m.Found : null;
            wayNote.Text = found != null ? found.Line : m.WayNote;
            wayNote.Foreground = found != null && found.Cure != Doctor.Cure.AllTraffic ? Ink.White : Ink.Grey;
            See(address, m.Reach == Reach.Chosen);
            ((TextBlock)((StackPanel)address.Content).Children[0]).Text = m.Address;
            ((TextBlock)more.Content).Text = found != null ? found.Button : m.Reach == Reach.Chosen ? "Как это сделать" : "Подробнее";

            See(left, m.Active);
            See(right, m.Active);
            activity.Text = m.Activity ?? "";
            speed.Text = m.Speed;
            spark.Show(m.Pace);
            down.Text = Model.Volume(m.Down);
            up.Text = Model.Volume(m.Up);
            sheet.InvalidateMeasure();
            sheet.InvalidateArrange();
        }

        void Keys(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, typing = Keyboard.FocusedElement is TextBox;
            if (e.Key == Key.Escape) m.Dismiss();
            else if (e.Key == Key.F1) m.Show(Pane.Help);
            else if (ctrl && e.Key == Key.Enter) m.Toggle();
            else if (ctrl && e.Key == Key.P) m.Show(Pane.Profiles);
            else if (ctrl && e.Key == Key.O) m.Choose();
            else if (ctrl && e.Key == Key.I && m.Current != null) m.Show(Pane.Details);
            else if (ctrl && e.Key == Key.V && !typing) m.Paste();
            else if (ctrl && e.Key == Key.C && !typing && m.Current != null) m.CopyAddress();
            else return;
            e.Handled = true;
        }
        void Dragged(object sender, DragEventArgs e)
        {
            bool good = e.Data.GetDataPresent(DataFormats.FileDrop) && m.Free && (m.Pane == Pane.None || m.Pane == Pane.Profiles) && m.Problem == null;
            e.Effects = good ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            if (good != dropping) { dropping = good; Refresh(); }
        }
        public bool MayClose;
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!MayClose)
            {
                if (!m.Close()) e.Cancel = true;
                else { e.Cancel = true; m.Quit(); }
            }
            base.OnClosing(e);
        }
        public void Front()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            SetForegroundWindow(new WindowInteropHelper(this).Handle);
        }
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    }
}
