using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Rayline
{
    /// Everything that opens over the main window takes the place of its column. No frame and no
    /// shadow: a panel is a title, rows between hairlines and at most three buttons.
    sealed class Panels : Grid
    {
        readonly Model m;
        readonly StackPanel column = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        /// What the present picture is made of. Another one needs new elements, else only the texts
        /// change, and nobody loses the place in a list or what is typed.
        string shape;
        readonly List<Action> living = new List<Action>();
        ScrollViewer scroll;
        StackPanel rows;
        double room = 400, width = 420;
        Pane last;

        public Panels(Model model)
        {
            m = model;
            Background = null;
            HorizontalAlignment = HorizontalAlignment.Left;
            Children.Add(column);
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        }
        public bool IsNeeded { get { return m.Problem != null || m.Leaving || m.Pane != Pane.None; } }

        public void Show(Plan plan)
        {
            width = plan.Column;
            Width = width + 16;
            Margin = new Thickness(plan.Left, 0, 0, 0);
            column.Width = width + 16;
            room = plan.Size.Height - 2 * plan.Mix(30, 44) - 48;
            string now = Shape(plan);
            if (now == shape) { foreach (var change in living) change(); return; }
            double offset = scroll != null && last == m.Pane ? scroll.VerticalOffset : 0;
            shape = now;
            // Another panel in the same place comes softly, the same one with other words at once.
            if (last != m.Pane && column.Children.Count > 0 && IsNeeded) { column.Opacity = 0; Move.Fade(column, 1, 200); Move.Slide(column, 10, 0, 0, 0, 260); }
            last = m.Pane;
            living.Clear();
            column.Children.Clear();
            scroll = null;
            if (!IsNeeded) return;
            if (m.Problem != null) Problem();
            else if (m.Leaving) Leave();
            else
            {
                Head();
                switch (m.Pane)
                {
                    case Pane.Profiles: Profiles(); break;
                    case Pane.Details: if (m.Current != null) Details(); break;
                    case Pane.Help: Help(); break;
                    case Pane.Ways: WaysPage(); break;
                    case Pane.Code: CodePage(); break;
                    case Pane.Sites: Sites(); break;
                    case Pane.Port: PortPage(); break;
                    case Pane.Rename: Rename(); break;
                    case Pane.Remove: Remove(); break;
                    case Pane.Update: NewBuild(); break;
                }
            }
            if (scroll != null && offset > 0) scroll.ScrollToVerticalOffset(offset);
            foreach (var change in living) change();
        }
        string Shape(Plan plan)
        {
            string size = plan.Size.Width + "x" + plan.Size.Height + "|";
            if (m.Problem != null) return size + "problem|" + m.Problem.Title + m.Problem.Hint + m.CanFallBack;
            if (m.Leaving) return size + "leave";
            string now = size + m.Pane + "|" + (m.Current == null ? "" : m.Current.Id) + "|" + m.Free + "|" + m.Phase + "|" + m.Importing + "|";
            switch (m.Pane)
            {
                case Pane.Profiles: return now + string.Join(",", m.Profiles.Select(p => p.Id + p.Name));
                case Pane.Details:
                    return now + m.RequireEch + m.EchBlock + "|" + m.Renewing + "|" + m.WithoutUdp + "|" + m.Restarts + "|" +
                        (m.Trouble == null ? "" : m.Trouble.Title) + "|" + m.Answer + "|" + (m.Current == null ? "" : m.Current.Padding + m.Current.Past) + "|" + m.LocalPort + m.Moved;
                // While somebody types, only the words below the field change.
                case Pane.Code: return size + "code";
                case Pane.Sites: return size + "sites|" + (m.Free || m.Importing);
                case Pane.Port: return size + "port";
                case Pane.Update: return size + "update|" + (m.Newer == null ? 0 : m.Newer.Build) + (m.Loading >= 0) + m.Active + (m.UpdateProblem == null ? "" : m.UpdateProblem.Title);
                case Pane.Rename: return size + "rename|" + m.Subject.Id;
                case Pane.Ways: return now + m.Reach + "|" + m.Tunnel + "|" + (m.WayProblem == null ? "" : m.WayProblem.Title) + m.LocalPort;
                default: return now;
            }
        }

        // MARK: parts

        void Add(UIElement e, double top = 16) { ((FrameworkElement)e).Margin = new Thickness(0, column.Children.Count == 0 ? 0 : top, 16, 0); column.Children.Add(e); }
        static string Title(Pane pane)
        {
            switch (pane)
            {
                case Pane.Profiles: return "Профили";
                case Pane.Details: return "Параметры профиля";
                case Pane.Help: return "Как подключиться";
                case Pane.Ways: return "Что идёт через сервер";
                case Pane.Code: return "Введите код";
                case Pane.Sites: return "Напрямую, мимо сервера";
                case Pane.Port: return "Порт на этом компьютере";
                case Pane.Rename: return "Имя профиля";
                case Pane.Update: return "Доступно обновление";
                default: return "Удалить профиль?";
            }
        }
        void Head()
        {
            var head = new DockPanel { LastChildFill = true };
            var cross = new Plate("Side", Make.Sign(Glyph.Cross, 11), () => m.Show(Pane.None), "Закрыть  Esc", "close-panel") { Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(cross, Dock.Right);
            head.Children.Add(cross);
            var title = Make.Word(Title(m.Pane), 24, FontWeights.SemiBold, Ink.White);
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Margin = new Thickness(-1, 0, 8, 0);
            AutomationProperties.SetAutomationId(title, "panel-title");
            head.Children.Add(title);
            Add(head);
        }
        Plate Action(string title, Action act, string glyph = null, string id = null) { return Big("Bright", title, 14.5, FontWeights.SemiBold, act, glyph, id); }
        Plate Side(string title, Action act, string glyph = null, double high = 44, string id = null)
        {
            var p = Big("Side", title, 14, FontWeights.Medium, act, glyph, id);
            p.Height = high;
            return p;
        }
        static Plate Big(string style, string title, double size, FontWeight weight, Action act, string glyph, string id)
        {
            var word = Make.Word(title, size, weight);
            var p = new Plate(style, glyph == null ? (object)word : Make.Row(8, Make.Sign(glyph, 14), word), act, null, id) { Height = 44, Padding = new Thickness(8, 0, 8, 0) };
            AutomationProperties.SetName(p, title);
            return p;
        }
        static Plate Small(string title, Action act, string id = null)
        {
            var p = new Plate("Side", Make.Word(title, 13, FontWeights.Medium), act, null, id)
            { Height = 28, Padding = new Thickness(12, 0, 12, 0), Radius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(p, title);
            return p;
        }
        /// Two buttons in one line, the first one small.
        static Grid Pair(FrameworkElement a, FrameworkElement b, double first = 132)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = first > 0 ? new GridLength(first) : new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(b, 2);
            g.Children.Add(a);
            g.Children.Add(b);
            return g;
        }
        /// Rows that can be longer than the window. `rest` is the height of all that stands around
        /// them. The lower edge fades, so that a sentence cut there does not look like its end.
        void Rows(double rest)
        {
            rows = new StackPanel { Width = width, HorizontalAlignment = HorizontalAlignment.Left };
            var view = new ScrollViewer
            {
                Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(60, room - rest), Focusable = false,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            view.ScrollChanged += (s, e) =>
            {
                bool more = view.VerticalOffset < view.ScrollableHeight - 2;
                view.OpacityMask = more ? new LinearGradientBrush(new GradientStopCollection { new GradientStop(Colors.Black, 0), new GradientStop(Colors.Black, 0.88), new GradientStop(Color.FromArgb(20, 0, 0, 0), 1) }, 90) : null;
            };
            scroll = view;
            Add(view);
            view.Margin = new Thickness(0, 16, 0, 0);
        }
        TextBlock Item(string label, string value, Brush tint = null, Func<string> now = null)
        {
            rows.Children.Add(Make.Hair());
            return Value(label, value, tint, now, null);
        }
        TextBlock Value(string label, string value, Brush tint, Func<string> now, FrameworkElement button)
        {
            var line = new DockPanel { MinHeight = 38 };
            if (button != null) { button.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(button, Dock.Right); line.Children.Add(button); }
            var name = Make.Lines(label, 13.5);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.Margin = new Thickness(0, 8, 12, 8);
            DockPanel.SetDock(name, Dock.Left);
            line.Children.Add(name);
            var text = Make.Lines(value, 14, FontWeights.Medium, tint ?? Ink.White);
            text.TextAlignment = TextAlignment.Right;
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(0, 8, 0, 8);
            line.Children.Add(text);
            if (now != null) living.Add(() => text.Text = now());
            rows.Children.Add(line);
            return text;
        }
        static TextBlock HintText(string text) { var t = Make.Lines(text, 13); t.Margin = new Thickness(0, 0, 0, 12); return t; }
        void Hint(string text) { rows.Children.Add(HintText(text)); }
        static StackPanel TroubleText(Issue issue)
        {
            var s = new StackPanel();
            var t = Make.Lines(issue.Title, 14, FontWeights.SemiBold, Ink.Signal);
            t.Margin = new Thickness(0, 0, 0, 4);
            s.Children.Add(t);
            s.Children.Add(HintText(issue.Hint));
            return s;
        }
        void Trouble(Issue issue) { rows.Children.Add(TroubleText(issue)); }
        void Flip(string glyph, string title, bool on, bool enabled, Action<bool> change, string id)
        {
            rows.Children.Add(Make.Hair());
            var line = new DockPanel { Height = 44 };
            var flip = new CheckBox { Style = Ink.Style("Flip"), IsChecked = on, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(flip, title);
            AutomationProperties.SetAutomationId(flip, id);
            flip.Click += (s, e) => change(flip.IsChecked == true);
            DockPanel.SetDock(flip, Dock.Right);
            line.Children.Add(flip);
            line.Children.Add(Make.Row(10, Make.Sign(glyph, 15, Ink.Light), Make.Word(title, 15, FontWeights.SemiBold, Ink.White)));
            rows.Children.Add(line);
        }
        static TextBox Field(string text, string name, string id)
        {
            var f = new TextBox { Style = Ink.Style("Field"), Text = text };
            AutomationProperties.SetName(f, name);
            AutomationProperties.SetAutomationId(f, id);
            f.Loaded += (s, e) => { f.Focus(); f.SelectAll(); };
            return f;
        }
        static FrameworkElement Lamp(bool on)
        {
            var g = new Grid { Width = 12, Height = 12 };
            g.Children.Add(new Ellipse { Stroke = on ? Ink.Light : Ink.Grey, StrokeThickness = 1.5 });
            if (on) g.Children.Add(new Ellipse { Fill = Ink.White, Margin = new Thickness(3) });
            return g;
        }

        // MARK: what the app has to say by itself

        void Problem()
        {
            var g = new Grid { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Left };
            g.Children.Add(new Ellipse { Stroke = Ink.Signal, StrokeThickness = 2.2 });
            g.Children.Add(new Border { Background = Ink.Signal, Height = 2.2, Margin = new Thickness(1), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(-45) });
            Add(g);
            var title = Make.Lines(m.Problem.Title, 25, FontWeights.Bold, Ink.White);
            AutomationProperties.SetAutomationId(title, "problem");
            Add(title);
            Add(Make.Lines(m.Problem.Hint, 15, null, Ink.Light));
            var ok = Action("Понятно", m.Dismiss, null, "ok");
            ok.IsDefault = true;
            var report = Side("Скопировать отчёт", m.CopyReport, Glyph.Copy, 44, "report");
            report.ToolTip = "Без адресов, кодов и сайтов. Отправьте его тому, кто дал вам доступ";
            living.Add(() => { report.IsEnabled = !m.Reporting; ((TextBlock)((StackPanel)report.Content).Children[1]).Text = m.Reporting ? "Собираем отчёт…" : m.Copied ? "Скопировано" : "Скопировать отчёт"; });
            Add(Pair(ok, report, 150), 22);
            if (m.CanFallBack)
            {
                var sites = Side("Включить «Только сайты»", m.FallBack, Glyph.Globe, 44, "fallback");
                living.Add(() => sites.IsEnabled = m.Free);
                Add(sites, 10);
            }
        }
        void Leave()
        {
            Add(Make.Lines("Оставить подключение?", 25, FontWeights.Bold, Ink.White));
            Add(Make.Lines("При работе в фоне Rayline можно открыть значком у часов. При выходе соединение закроется, и интернет будет работать как обычно.", 15, null, Ink.Light));
            var stay = Action("Оставить у часов", m.Stay, null, "stay");
            stay.IsDefault = true;
            Add(stay, 22);
            Add(Side("Отключить и выйти", m.Quit, null, 44, "quit"), 10);
            Add(Side("Отмена", m.Dismiss, null, 44, "cancel"), 10);
        }

        // MARK: the panels

        void Profiles()
        {
            if (m.Profiles.Count == 0)
            {
                Rows(200);
                rows.Children.Add(Make.Hair());
                var t = Make.Lines("Здесь появятся добавленные серверы.", 15, FontWeights.Medium, Ink.White);
                t.Margin = new Thickness(0, 12, 0, 12);
                rows.Children.Add(t);
                Hint("Выберите файл .rayline или client.json с открытым сертификатом рядом. Строку kvant:// из сообщения можно вставить. Rayline сохранит локальную копию. Подключение включается отдельно.");
                rows.Children.Add(Make.Hair());
            }
            else
            {
                Rows(114 + (m.Free ? 0 : 34));
                foreach (var p in m.Profiles) { rows.Children.Add(Make.Hair()); rows.Children.Add(ProfileRow(p)); }
                rows.Children.Add(Make.Hair());
                if (!m.Free) Add(Make.Lines(m.Renewing ? "Сменить профиль можно после обновления." : "Чтобы сменить профиль, отключитесь.", 13));
            }
            var add = Action("Добавить профиль", m.Choose, Glyph.Plus, "add-profile");
            add.IsEnabled = m.Free;
            if (m.Current != null) Add(Pair(Side("Параметры", () => m.Show(Pane.Details)), add)); else Add(add);
            var paste = Side("Вставить строку kvant://", m.Paste, Glyph.Paste);
            paste.IsEnabled = m.Free;
            Add(paste, 10);
        }
        FrameworkElement ProfileRow(Profile p)
        {
            bool active = m.Current == p;
            var line = new DockPanel { Margin = new Thickness(-8, 1, 0, 1) };
            foreach (var b in new[] {
                new Plate("Plain", Make.Sign(Glyph.Trash, 14, Ink.Light), () => m.Show(Pane.Remove, p), "Удалить " + p.Name),
                new Plate("Plain", Make.Sign(Glyph.Pencil, 14, Ink.Light), () => m.Show(Pane.Rename, p), "Переименовать " + p.Name) })
            {
                b.Width = b.Height = 34;
                b.IsEnabled = m.Free;
                b.Opacity = m.Free ? 1 : 0.4;
                DockPanel.SetDock(b, Dock.Right);
                line.Children.Add(b);
            }
            var words = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Make.Word(p.Name, 15, FontWeights.SemiBold, m.Free || active ? Ink.White : Ink.Grey));
            var about = Make.Word(p.Method + " · " + p.Addresses, 13, FontWeights.Normal, active ? Ink.Light : Ink.Grey);
            about.Margin = new Thickness(0, 2, 0, 0);
            words.Children.Add(about);
            var inside = new DockPanel();
            var lamp = Lamp(active);
            lamp.VerticalAlignment = VerticalAlignment.Center;
            inside.Children.Add(lamp);
            inside.Children.Add(words);
            var row = new Plate("Plain", inside, () => { if (m.Free) m.Select(p); else if (active) m.Show(Pane.Details); })
            { Height = 56, Padding = new Thickness(8, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, IsEnabled = m.Free || active };
            AutomationProperties.SetName(row, (active ? "Выбран профиль " : "Выбрать профиль ") + p.Name);
            line.Children.Add(row);
            return line;
        }
        /// For a profile that came with a code. Typed or pasted, it looks as it was printed.
        void CodePage()
        {
            Add(Make.Lines("Профиль зашифрован. Введите код, который прислали отдельно от него.", 15, null, Ink.Light));
            var field = Field("", "Код", "code");
            field.FontFamily = Ink.Mono;
            field.FontSize = 16;
            field.CharacterCasing = CharacterCasing.Upper;
            Add(field);
            var below = new ContentControl { Focusable = false };
            Add(below);
            var open = Action("Открыть профиль", () => m.Unlock(field.Text), null, "unlock");
            open.IsDefault = true;
            Add(Pair(Side("Отмена", () => m.Show(Pane.None)), open));
            Action change = () =>
            {
                below.Content = m.CodeProblem != null ? (object)TroubleText(m.CodeProblem)
                    : HintText(Code.IsCyrillic(field.Text) ? "Включена русская раскладка, а в коде латинские буквы."
                        : "Набрано " + Math.Min(Code.Length, Code.Letters(field.Text).Length) + " из 25. Регистр, пробелы и дефисы не важны. Rayline код не сохраняет.");
                open.IsEnabled = Code.IsComplete(field.Text) && !m.Importing;
                field.IsReadOnly = m.Importing;
                ((TextBlock)open.Content).Text = m.Importing ? "Открываем…" : "Открыть профиль";
            };
            bool own = false;
            string old = "";
            field.TextChanged += (s, e) =>
            {
                if (own) return;
                // In the middle of it nothing moves under the hands.
                if (field.Text.StartsWith(old) || field.Text.Length > 40 || Math.Abs(field.Text.Length - old.Length) > 2)
                {
                    own = true;
                    string good = Code.Grouped(field.Text);
                    if (good != field.Text) { field.Text = good; field.CaretIndex = good.Length; }
                    own = false;
                }
                old = field.Text;
                m.ClearCodeProblem();
                change();
            };
            living.Add(change);
        }
        void Rename()
        {
            var p = m.Subject;
            var field = Field(p.Name, "Имя профиля", "name");
            field.MaxLength = 36;
            Add(field);
            Add(HintText("Имя будет видно только на этом компьютере. Не используйте в нём секреты."));
            var save = Action("Сохранить", () => m.Rename(p, field.Text), null, "save");
            save.IsDefault = true;
            field.TextChanged += (s, e) => save.IsEnabled = field.Text.Trim().Length > 0;
            Add(Pair(Side("Отмена", () => m.Show(Pane.Profiles)), save), 4);
        }
        void Remove()
        {
            var p = m.Subject;
            Add(Make.Lines("Rayline удалит локальную копию «" + p.Name + "». Исходные файлы и настройки сервера сохранятся.", 15, null, Ink.Light));
            Add(Pair(Side("Отмена", () => m.Show(Pane.Profiles)), Action("Удалить копию", () => m.Remove(p), Glyph.Trash, "remove")), 22);
        }
        void Server()
        {
            rows.Children.Add(Make.Hair());
            var check = Small("Проверить", m.Ask);
            check.IsEnabled = m.Answer != -1;
            bool bad = m.Trouble != null && m.Answer != -1;
            Value("Связь с сервером", m.Answer == -1 ? "Проверяем…" : bad ? "Нет" : m.Answer > 0 ? "Есть, " + m.Answer + " мс" : "Не проверялась",
                m.Answer == -1 || !bad && m.Answer == 0 ? Ink.Grey : bad ? Ink.Signal : Ink.White, null, check);
            if (bad) Trouble(m.Trouble);
        }
        void Details()
        {
            var p = m.Current;
            var top = new DockPanel();
            var address = new Plate("Plain", Make.Row(8, Make.Word(m.Address, 15, FontWeights.Medium), Make.Sign(Glyph.Copy, 13, Ink.Light)), m.CopyAddress, "Скопировать адрес прокси")
            { Padding = new Thickness(7, 5, 7, 5), Radius = new CornerRadius(7), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, -4, -7, 0) };
            DockPanel.SetDock(address, Dock.Right);
            top.Children.Add(address);
            var words = new StackPanel();
            words.Children.Add(Make.Word(p.Name, 16, FontWeights.SemiBold, Ink.White));
            var state = Make.Word("", 13.5, FontWeights.Normal);
            state.Margin = new Thickness(0, 3, 0, 0);
            living.Add(() =>
            {
                state.Text = m.Renewing ? "Обновляем профиль…" : m.Notice ?? m.Headline;
                state.Foreground = m.Concern != null || m.EchBlock != null ? Ink.Signal : m.Running ? Ink.Light : Ink.Grey;
            });
            words.Children.Add(state);
            top.Children.Add(words);
            Add(top);
            Rows(132);
            if (m.Running) Server();

            Flip(Glyph.Lock, "Только ECH", m.RequireEch, m.Free, m.SetEch, "ech");
            if (m.EchBlock != null) Trouble(m.EchBlock);
            else Hint(m.RequireEch ? "Все профили подключаются по IP без поиска через DNS. Запасной сервер пробуем только при сбое."
                : "Блокирует запуск без ECH или с поиском сервера через DNS. Действует для всех профилей.");

            if (p.IsAllPrivate)
            {
                Item("Вид соединения", m.Renewing ? "Проверяем вход на сервер…" : p.HasOldLook ? "Прежний" : "Новый");
                if (p.HasOldLook && m.Free)
                {
                    var renew = Side("Обновить вид соединения", m.Renew, Glyph.Turn, 38);
                    renew.Margin = new Thickness(0, 0, 0, 12);
                    rows.Children.Add(renew);
                    Hint("Новый вид делает начало соединения похожим на Chrome и дополняет первые блоки данных. Сервер нужен версии 0.8.0 или новее.");
                }
            }
            Padding(p);

            rows.Children.Add(Make.Hair());
            Value("Напрямую", p.Past, p.Past == "Ничего" ? Ink.Grey : Ink.White, null, Small(m.Free ? "Изменить" : "Показать", () => m.Show(Pane.Sites), "edit-sites"));
            rows.Children.Add(Make.Hair());
            Value("Порт на этом компьютере", m.LocalPort.ToString(), null, null, m.Free ? Small("Изменить", () => m.Show(Pane.Port), "edit-port") : null);
            if (m.Moved != 0) Hint("Порт " + m.Moved + " занят, поэтому до отключения работает " + m.LocalPort + ". Укажите его там, где адрес вписан вручную. Чтобы номер не менялся, отключитесь и задайте свой.");

            if (m.Running)
            {
                Item("Текущий запуск", m.Activity, null, () => m.Activity);
                Item("Получено / отправлено", "", null, () => Model.Volume(m.Down) + " / " + Model.Volume(m.Up));
            }
            if (m.Restarts > 0) Item("Перезапуски ядра после сбоя", m.Restarts.ToString(), Ink.Signal);
            Item("Транспорт", p.Transports);
            if (p.HasOtherWay) Item("Сайты идут по", p.SitesOver + (p.OtherWay ? ", подобрано для этой сети" : ""));
            if (p.CanMoveCalls) Item("Звонки идут по", p.CallsByTcp ? "HTTP/2, сеть портит UDP" : m.WithoutUdp ? "HTTP/2" : "HTTP/3");
            if (m.WithoutUdp) Hint(Issue.WithoutUdp);
            Item("Доступ к узлу", p.Addresses);
            Item("Внутреннее имя", p.IsEch ? "ECH обязателен" : "Без ECH");
            Item("DNS для адреса узла", m.RequireEch || p.NoLocalDns ? "Запрещён" : "Разрешён");
            if (p.IsAllPrivate) Item("Новый канал TLS", "1.3");
            Item("Локальная служба DNS", p.HasDns ? "В профиле" : "Отключена");
            Item("Запасной Xray", p.HasReserve ? "В профиле" : "Не задан");
            Item("Лимит соединений", p.Limit.ToString());
            Item("Правила маршрутов", p.Rules.ToString());
            Item("Ядро", Names.Core);
            rows.Children.Add(Make.Hair());
            var end = Make.Lines("IP сервера и внешнее имя ECH остаются видимыми провайдеру.", 13);
            end.Margin = new Thickness(0, 12, 0, 16);
            rows.Children.Add(end);
            Add(Pair(Side("Как подключиться", () => m.Show(Pane.Help), Glyph.Help), Action("Готово", () => m.Show(Pane.None)), 0));
        }
        void Padding(Profile p)
        {
            if (!p.IsAllPrivate) return;
            if (!m.Free || !p.CanChoosePadding)
            {
                Item("Заполнение", string.Join(", ", p.CanChoosePadding && p.Padding != null ? new[] { Profile.Title(p.Padding) } : p.Paddings.Select(Profile.Title)));
                return;
            }
            Item("Заполнение в профиле", Profile.Title(p.Paddings[0]));
            var all = new[] { (string)null }.Concat(Profile.Choices).ToArray();
            var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
            foreach (var one in all)
            {
                string value = one;
                bool on = p.Padding == one;
                string title = one == null ? "Из профиля" : Profile.Title(one);
                var b = new Plate("Plain", Make.Word(title, 12.5, on ? FontWeights.SemiBold : FontWeights.Normal), () => m.SetPadding(value)) { Height = 30, Radius = new CornerRadius(7) };
                if (on) b.Background = Ink.Mid;
                AutomationProperties.SetName(b, title);
                g.Children.Add(b);
            }
            rows.Children.Add(new Border { Child = g, BorderBrush = Ink.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(3), Margin = new Thickness(0, 0, 0, 10) });
            string now = p.Padding ?? p.Paddings[0];
            Hint(now == "shield" ? "Shield выравнивает размеры коротких блоков TCP в пределах лимита. Расход трафика вырастет. Сервер нужен версии 0.7 или новее."
                : now == "efficient" ? "Efficient экономит трафик. Размеры коротких блоков TCP чаще остаются видимыми. Сервер нужен версии 0.7 или новее."
                : now == "cover" ? "Cover дополняет первые блоки каждого соединения, дальше экономит трафик. Сервер нужен версии 0.8 или новее."
                : now == "balanced" ? "Balanced выравнивает короткие блоки TCP даже в длинной серии. Расход трафика выше. Работает с сервером 0.6."
                : "Balanced работает с сервером 0.6. Для Shield и Efficient нужен сервер 0.7, для Cover 0.8.");
        }
        void NewBuild()
        {
            var u = m.Newer;
            if (u == null) return;
            Add(Make.Lines("Сборка " + u.Build + (u.Date == default(DateTime) ? "" : " от " + u.Date.ToString("d MMMM", new System.Globalization.CultureInfo("ru-RU"))) + ". Сейчас стоит " + Names.Build + ".", 14, null, Ink.Light), 8);
            bool loading = m.Loading >= 0;
            Rows(190);
            foreach (var note in u.Notes)
            {
                rows.Children.Add(Make.Hair());
                var line = new DockPanel { Margin = new Thickness(0, 11, 0, 11) };
                var sign = Make.Sign(Glyph.Check, 13, Ink.Light);
                sign.VerticalAlignment = VerticalAlignment.Top;
                sign.Margin = new Thickness(0, 4, 12, 0);
                line.Children.Add(sign);
                line.Children.Add(Make.Lines(note, 14, null, Ink.White));
                rows.Children.Add(line);
            }
            rows.Children.Add(Make.Hair());
            if (m.UpdateProblem != null && !loading) { var t = TroubleText(m.UpdateProblem); Add(t); }
            if (loading)
            {
                var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Ink.Panel };
                var bar = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Ink.Light, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
                track.Child = bar;
                var words = Make.Word("", 14, FontWeights.Medium, Ink.White);
                living.Add(() =>
                {
                    bar.Width = width * Math.Max(0, m.Loading);
                    words.Text = m.Loading >= 1 ? "Разрешите установку в окне Windows" : "Скачиваем, " + (int)(100 * Math.Max(0, m.Loading)) + " % из " + Model.Volume(u.Size);
                });
                Add(words, 18);
                Add(track, 10);
                Add(Side("Отмена", m.StopLoading, null, 44, "cancel"));
                return;
            }
            Add(HintText(m.Active ? "Соединение прервётся на несколько секунд и включится снова. Профили и настройки останутся." : "Windows спросит разрешение. Профили и настройки останутся."), 14);
            var go = Action("Обновить", m.LoadUpdate, null, "load-update");
            go.IsDefault = true;
            Add(Pair(Side("Позже", () => m.Show(Pane.None), null, 44, "later"), go), 4);
        }
        void PortPage()
        {
            var field = Field(m.LocalPort.ToString(), "Порт на этом компьютере", "port");
            Add(field);
            var below = HintText("");
            Add(below);
            if (m.OwnPort != null)
            {
                var usual = Small("Как обычно, " + Model.UsualPort, () => { m.SetPort(null); m.Show(Pane.Details); });
                usual.HorizontalAlignment = HorizontalAlignment.Left;
                Add(usual, 0);
            }
            var save = Action("Сохранить", () => { m.SetPort(int.Parse(field.Text)); m.Show(Pane.Details); }, null, "save");
            save.IsDefault = true;
            Add(Pair(Side("Отмена", () => m.Show(Pane.Details)), save));
            Action change = () =>
            {
                string clean = Port.Digits(field.Text);
                if (clean != field.Text) { field.Text = clean; field.CaretIndex = clean.Length; }
                int port;
                save.IsEnabled = int.TryParse(clean, out port) && Port.IsGood(port);
                below.Text = save.IsEnabled || clean == ""
                    ? "Через этот порт программы на вашем компьютере передают трафик в Rayline. Снаружи его не видно, поэтому номер может быть любым. Если он окажется занят, Rayline возьмёт соседний. Действует для всех профилей."
                    : "Подойдёт число от 1024 до 65535.";
            };
            field.TextChanged += (s, e) => change();
            change();
        }
        void Sites()
        {
            var p = m.Current;
            if (p == null) return;
            bool free = m.Free || m.Importing;
            Rows(76);
            bool home = p.Home;
            Flip(Glyph.House, "Домашняя сеть", home, free, on => home = on, "home");
            Hint("Роутер и принтер. Через сервер они не открываются.");
            rows.Children.Add(Make.Hair());
            var head = Make.Word("Сайты и сети", 15, FontWeights.SemiBold, Ink.White);
            head.Margin = new Thickness(0, 12, 0, 4);
            rows.Children.Add(head);
            Hint("По одному в строке, например bank.example или 203.0.113.0/24. www и другие части сайта тоже.");
            var field = Field(p.Sites, "Сайты и сети, по одному в строке", "sites");
            field.FontFamily = Ink.Mono;
            field.FontSize = 14;
            field.AcceptsReturn = true;
            field.Height = 118;
            field.Padding = new Thickness(8, 8, 8, 8);
            field.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            field.IsReadOnly = !m.Free;
            field.Margin = new Thickness(0, 0, 0, 12);
            rows.Children.Add(field);
            var below = new ContentControl { Focusable = false };
            rows.Children.Add(below);
            var save = Action("Сохранить", () => m.SetSites(field.Text, home), null, "save");
            living.Add(() =>
            {
                save.IsEnabled = m.Free;
                ((TextBlock)save.Content).Text = m.Importing ? "Сохраняем…" : "Сохранить";
                below.Content = m.SitesProblem != null ? (object)TroubleText(m.SitesProblem)
                    : HintText(!free ? "Чтобы изменить список, отключитесь."
                        : "Эти сайты увидят ваш обычный адрес, а провайдер увидит их имена. Их ищет DNS этого компьютера. С режимом «Весь трафик» список не работает. Добавляйте сайты, которым доверяете.");
            });
            Add(Pair(Side(free ? "Отмена" : "Назад", () => m.Show(m.SitesFrom == Pane.Sites ? Pane.None : m.SitesFrom)), save));
        }
        /// What each of the three ways means.
        void WaysPage()
        {
            Rows(76);
            Way(Reach.All, Glyph.Phone, "Весь трафик", "Сайты, звонки, игры и все остальные программы. Rayline ставит виртуальную сетевую карту и закрывает другие пути: если связь прервётся, мимо сервера ничего не уйдёт. Домашняя сеть остаётся доступной. Другой VPN на это время надо выключить.");
            if (m.WayProblem != null && m.Reach == Reach.All) Trouble(m.WayProblem);
            Way(Reach.Sites, Glyph.Globe, "Только сайты", "Браузеры и программы, которые берут прокси из настроек Windows. Звонки, игры и часть программ идут мимо сервера, и в них виден ваш адрес. Прежнюю настройку Rayline вернёт при отключении, выходе и сбое.");
            if (m.WayProblem != null && m.Reach == Reach.Sites) Trouble(m.WayProblem);
            Way(Reach.Chosen, Glyph.Window, "Вручную", "Только программы, в которые вы сами впишете адрес " + m.Address + ". Подойдёт SOCKS5 или HTTP, без логина и пароля.");
            rows.Children.Add(Make.Hair());
            var done = Action("Готово", () => m.Show(Pane.None));
            done.IsDefault = true;
            Add(done);
        }
        void Way(Reach reach, string glyph, string title, string text)
        {
            rows.Children.Add(Make.Hair());
            bool on = m.Reach == reach;
            var line = new DockPanel { Height = 44 };
            if (on) { var now = Make.Word("Выбрано", 13, FontWeights.Medium, Ink.Light); now.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(now, Dock.Right); line.Children.Add(now); }
            else
            {
                var b = Small("Выбрать", () => m.Choose(reach));
                b.IsEnabled = m.Free || m.Active;
                DockPanel.SetDock(b, Dock.Right);
                line.Children.Add(b);
            }
            line.Children.Add(Make.Row(10, Make.Sign(glyph, 15, Ink.Light), Make.Word(title, 15, FontWeights.SemiBold, Ink.White)));
            rows.Children.Add(line);
            Hint(text);
        }
        void Note(string glyph, string title, string text)
        {
            rows.Children.Add(Make.Hair());
            var line = new DockPanel { Margin = new Thickness(0, 13, 0, 13) };
            var sign = Make.Sign(glyph, 15, Ink.Light);
            sign.VerticalAlignment = VerticalAlignment.Top;
            sign.Margin = new Thickness(0, 3, 12, 0);
            sign.Width = 20;
            line.Children.Add(sign);
            var words = new StackPanel();
            words.Children.Add(Make.Lines(title, 15, FontWeights.SemiBold, Ink.White));
            var t = Make.Lines(text);
            t.Margin = new Thickness(0, 4, 0, 0);
            words.Children.Add(t);
            line.Children.Add(words);
            rows.Children.Add(line);
        }
        void Help()
        {
            Rows(50);
            if (m.Current == null) Note(Glyph.Folder, "Добавьте профиль", "Перетащите в окно файл .rayline и введите код к нему. Файл и код присылает владелец сервера, лучше двумя разными путями.");
            Note(Glyph.Power, "Нажмите кнопку в середине", "Слово «Подключено» появится только после проверки. Ещё одно нажатие отключает Rayline, и интернет работает как раньше.");
            Note(Glyph.Phone, "Весь трафик", "Через сервер идёт всё: сайты, звонки, игры. Это основной режим.");
            Note(Glyph.Globe, "Только сайты", "Через сервер идут браузеры и программы, которые берут прокси из настроек Windows. Звонки и игры идут мимо.");
            Note(Glyph.Window, "Вручную", "В настройках прокси своей программы выберите SOCKS5 или HTTP и впишите этот адрес без логина и пароля.");
            if (m.Current != null)
            {
                var copy = Side(m.Address, m.CopyAddress, Glyph.Copy, 38);
                copy.Margin = new Thickness(32, 0, 0, 14);
                rows.Children.Add(copy);
            }
            Note(Glyph.Computer, "Если окно закрыть", "Rayline может остаться значком у часов и работать дальше. При выходе он вернёт прежние настройки Windows.");
            Note(Glyph.Help, "Если что-то не работает", "Скопируйте отчёт, пока всё сломано, и отправьте его тому, кто дал вам доступ. В нём нет адресов, кодов и названий сайтов.");
            var report = Side("Скопировать отчёт", m.CopyReport, Glyph.Copy, 38, "report");
            report.Margin = new Thickness(32, 0, 0, 14);
            living.Add(() => { report.IsEnabled = !m.Reporting; ((TextBlock)((StackPanel)report.Content).Children[1]).Text = m.Reporting ? "Собираем отчёт…" : m.Copied ? "Скопировано" : "Скопировать отчёт"; });
            rows.Children.Add(report);
            Note(Glyph.Turn, "Обновления", "Rayline проверяет их при каждом запуске и предлагает сам. Сейчас стоит сборка " + Names.Build + ".");
            var look = Side("Проверить сейчас", () => m.LookForUpdate(true), Glyph.Turn, 38, "look-update");
            look.Margin = new Thickness(32, 0, 0, 14);
            living.Add(() => { look.IsEnabled = !m.Looking; ((TextBlock)((StackPanel)look.Content).Children[1]).Text = m.Looking ? "Проверяем…" : m.Notice ?? "Проверить сейчас"; });
            rows.Children.Add(look);
            var end = new DockPanel();
            var right = Make.Word("Ядро: " + Names.Core, 13, FontWeights.Normal, Ink.Grey);
            DockPanel.SetDock(right, Dock.Right);
            end.Children.Add(right);
            end.Children.Add(Make.Word("Rayline для Windows, сборка " + Names.Build, 13, FontWeights.Medium, Ink.Grey));
            Add(end);
        }
    }
}
