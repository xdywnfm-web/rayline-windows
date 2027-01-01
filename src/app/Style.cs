using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Rayline
{
    static class Ink
    {
        /// The first field, as the others come out of it.
        public static readonly ResourceDictionary Look = Load();
        static ResourceDictionary Load()
        {
            var me = Assembly.GetExecutingAssembly();
            using (var s = new System.IO.StreamReader(me.GetManifestResourceStream("Look.xaml")))
            {
                // The installer uses the same look under its own name.
                string text = s.ReadToEnd().Replace("assembly=Rayline\"", "assembly=" + me.GetName().Name + "\"");
                var look = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(text);
                foreach (var brush in look.Values.OfType<Brush>()) if (brush.CanFreeze) brush.Freeze();
                return look;
            }
        }
        static Brush Brush(string name) { return (Brush)Look[name]; }
        public static readonly Brush Night = Brush("Night"), Mid = Brush("Mid"), Violet = Brush("Violet"), Light = Brush("Light"),
            White = Brush("White"), Grey = Brush("Grey"), Line = Brush("Line"), Panel = Brush("Panel"), Signal = Brush("Signal");
        public static Style Style(string name) { return (Style)Look[name]; }
        /// What Windows 11 uses itself, and what Windows 10 has instead.
        public static readonly FontFamily Text = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily Head = new FontFamily("Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily Signs = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas");
    }

    /// The signs of the font of Windows that are used here.
    static class Glyph
    {
        public const string Power = "\uE7E8", Plus = "\uE710", Copy = "\uE8C8", Check = "\uE73E", Down = "\uE70D", Cross = "\uE8BB",
            Minimize = "\uE921", Pencil = "\uE70F", Trash = "\uE74D", Lock = "\uE72E", House = "\uE80F", Globe = "\uE774", Help = "\uE897",
            Gear = "\uE713", Turn = "\uE72C", Phone = "\uE717", Folder = "\uE8B7", Paste = "\uE77F", Window = "\uE737", Computer = "\uE7F4", Drop = "\uE896";
    }

    /// Every button of the window.
    public sealed class Plate : Button
    {
        public static readonly DependencyProperty RadiusProperty =
            DependencyProperty.Register("Radius", typeof(CornerRadius), typeof(Plate), new PropertyMetadata(new CornerRadius(10)));
        public CornerRadius Radius { get { return (CornerRadius)GetValue(RadiusProperty); } set { SetValue(RadiusProperty, value); } }
        /// Tells the figure what the pointer does with the button that it draws.
        internal void Draw(Cloud cloud)
        {
            Action tell = () => cloud.Touch(IsMouseOver && IsEnabled, IsPressed);
            MouseEnter += (s, e) => tell();
            MouseLeave += (s, e) => tell();
            IsEnabledChanged += (s, e) => tell();
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(IsPressedProperty, typeof(Plate)).AddValueChanged(this, (s, e) => tell());
        }

        internal Plate(string style, object content, Action act, string name = null, string id = null)
        {
            Style = Ink.Style(style);
            Content = content;
            if (act != null) Click += (s, e) => act();
            if (name != null) { ToolTip = name; AutomationProperties.SetName(this, name); }
            if (id != null) AutomationProperties.SetAutomationId(this, id);
        }
    }

    /// Movements of texts and panels, as often as the monitor can show them.
    static class Move
    {
        public static bool IsQuiet { get { return !SystemParameters.ClientAreaAnimation; } }
        static readonly IEasingFunction soft = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });
        static IEasingFunction Frozen(CubicEase e) { e.Freeze(); return e; }
        public static void Fade(UIElement e, double to, int time, int after = 0, Action then = null)
        {
            if (IsQuiet) { e.BeginAnimation(UIElement.OpacityProperty, null); e.Opacity = to; if (then != null) then(); return; }
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(time)) { BeginTime = TimeSpan.FromMilliseconds(after), EasingFunction = soft };
            if (then != null) a.Completed += (s, x) => then();
            e.BeginAnimation(UIElement.OpacityProperty, a);
        }
        /// From where it is to its own place, or away from it.
        public static void Slide(UIElement e, double fromX, double fromY, double toX, double toY, int time, int after = 0)
        {
            var place = e.RenderTransform as TranslateTransform;
            if (place == null || place.IsFrozen) e.RenderTransform = place = new TranslateTransform();
            if (IsQuiet) { place.BeginAnimation(TranslateTransform.XProperty, null); place.BeginAnimation(TranslateTransform.YProperty, null); return; }
            (place.X, place.Y) = (fromX, fromY);
            var begin = TimeSpan.FromMilliseconds(after);
            place.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(fromX, toX, TimeSpan.FromMilliseconds(time)) { BeginTime = begin, EasingFunction = soft });
            place.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, toY, TimeSpan.FromMilliseconds(time)) { BeginTime = begin, EasingFunction = soft });
        }
        /// WPF would stop at 60 pictures in a second.
        public static void Quicken()
        {
            int rate = Math.Max(60, Cloud.RefreshOf(IntPtr.Zero));
            Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata((int?)rate));
        }
    }

    static class Make
    {
        /// One line. Numbers keep their width, so nothing jumps while they count.
        public static TextBlock Word(string text, double size, FontWeight weight, Brush color = null)
        {
            var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis };
            if (size >= 20) t.FontFamily = Ink.Head;
            if (color != null) t.Foreground = color;
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            return t;
        }
        /// Sentences, as many lines as they need.
        public static TextBlock Lines(string text, double size = 13.5, FontWeight? weight = null, Brush color = null)
        {
            var t = Word(text, size, weight ?? FontWeights.Normal, color ?? Ink.Grey);
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.None;
            t.LineHeight = Math.Round(size * 1.42);
            return t;
        }
        public static TextBlock Sign(string glyph, double size, Brush color = null)
        {
            var t = new TextBlock { Text = glyph, FontFamily = Ink.Signs, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
            if (color != null) t.Foreground = color;
            AutomationProperties.SetName(t, " ");
            return t;
        }
        public static StackPanel Row(double gap, params UIElement[] all)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < all.Length; i++)
            {
                var e = all[i] as FrameworkElement;
                if (e != null) { if (i > 0) e.Margin = new Thickness(gap + e.Margin.Left, e.Margin.Top, e.Margin.Right, e.Margin.Bottom); e.VerticalAlignment = VerticalAlignment.Center; }
                row.Children.Add(all[i]);
            }
            return row;
        }
        public static FrameworkElement Hair() { return new Border { Height = 1, Background = Ink.Line, Opacity = 0.75, SnapsToDevicePixels = true }; }
    }

    /// Two drops with a gap between them, see macos/App/Drops.swift.
    static class Drops
    {
        public static Geometry Shape(bool upper)
        {
            double up = upper ? -1 : 1;
            Func<double, double, Point> at = (x, y) => new Point(x, y * up);
            var figure = new PathFigure { StartPoint = at(0, 0.9), IsClosed = true };
            figure.Segments.Add(new BezierSegment(at(1.8, 3.2), at(7, 5.6), at(7, 9.6), true));
            figure.Segments.Add(new BezierSegment(at(7, 13.7), at(3.9, 16.2), at(0, 16.2), true));
            figure.Segments.Add(new BezierSegment(at(-3.9, 16.2), at(-7, 13.7), at(-7, 9.6), true));
            figure.Segments.Add(new BezierSegment(at(-7, 5.6), at(-1.8, 3.2), at(0, 0.9), true));
            var g = new PathGeometry(new[] { figure }) { Transform = new RotateTransform(24) };
            g.Freeze();
            return g;
        }
        public static FrameworkElement Picture(double height)
        {
            var c = new Canvas { Width = 24, Height = 32 };
            foreach (bool upper in new[] { true, false })
            {
                var p = new Path { Data = Shape(upper), Fill = upper ? Ink.White : Ink.Violet };
                Canvas.SetLeft(p, 12);
                Canvas.SetTop(p, 16);
                c.Children.Add(p);
            }
            return new Viewbox { Child = c, Height = height, Width = height * 0.75 };
        }
        /// For the place beside the clock: full while the proxy runs, an outline otherwise, orange in trouble.
        public static System.Drawing.Icon TrayIcon(bool full, bool trouble, bool lightTaskbar)
        {
            int size = Math.Max(16, (int)System.Windows.Forms.SystemInformation.SmallIconSize.Width);
            var v = new DrawingVisual();
            using (var d = v.RenderOpen())
            {
                d.PushTransform(new TranslateTransform(size / 2.0, size / 2.0));
                d.PushTransform(new ScaleTransform(size / 33.0, size / 33.0));
                Brush plain = lightTaskbar ? Ink.Night : Ink.White;
                foreach (bool upper in new[] { true, false })
                {
                    Brush b = trouble ? Ink.Signal : full && !upper ? (lightTaskbar ? Ink.Violet : Ink.Light) : plain;
                    if (full || trouble) d.DrawGeometry(b, null, Shape(upper));
                    else
                    {
                        // Only the inner half of the line, so that the gap between the drops stays.
                        d.PushClip(Shape(upper));
                        d.DrawGeometry(null, new Pen(b, 5), Shape(upper));
                        d.Pop();
                    }
                }
            }
            var picture = new System.Windows.Media.Imaging.RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            picture.Render(v);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
            var m = new System.IO.MemoryStream();
            png.Save(m);
            using (var b = new System.Drawing.Bitmap(m))
            {
                var handle = b.GetHicon();
                try { return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(handle).Clone(); } finally { DestroyIcon(handle); }
            }
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    }

    /// A few ways, one of them chosen. The light slides to the chosen one.
    sealed class Ways : Border
    {
        readonly Canvas canvas = new Canvas();
        readonly Border light = new Border { Background = new SolidColorBrush(Color.FromArgb(77, 124, 58, 237)), BorderBrush = new SolidColorBrush(Color.FromArgb(97, 167, 139, 250)), BorderThickness = new Thickness(1) };
        readonly List<Plate> parts = new List<Plate>();
        int chosen = -1;
        double size, height;
        public Ways(string[] names, string id, Action<int> pick)
        {
            Background = Ink.Panel;
            Child = canvas;
            canvas.Children.Add(light);
            for (int i = 0; i < names.Length; i++)
            {
                int n = i;
                var p = new Plate("Plain", Make.Word(names[i], 13, FontWeights.Medium), () => pick(n), null, id + "-" + i);
                AutomationProperties.SetName(p, names[i]);
                parts.Add(p);
                canvas.Children.Add(p);
            }
        }
        public void Show(int now, double fontSize, double high, bool quiet)
        {
            bool resized = size != fontSize || height != high;
            if (!resized && now == chosen) return;
            (size, height) = (fontSize, high);
            double x = 3, left = 0, width = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                var word = (TextBlock)parts[i].Content;
                word.FontSize = fontSize;
                word.Foreground = i == now ? Ink.White : Ink.Grey;
                word.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double w = Math.Ceiling(word.DesiredSize.Width + high * 1.04);
                parts[i].Width = w;
                parts[i].Height = high - 6;
                parts[i].Radius = new CornerRadius(high / 2 - 3);
                Canvas.SetLeft(parts[i], x);
                Canvas.SetTop(parts[i], 3);
                if (i == now) { left = x; width = w; }
                x += w;
            }
            Height = high;
            Width = x + 3;
            CornerRadius = light.CornerRadius = new CornerRadius(high / 2);
            light.Height = high - 6;
            Canvas.SetTop(light, 3);
            bool jump = chosen < 0 || resized || quiet;
            chosen = now;
            if (jump)
            {
                light.BeginAnimation(Canvas.LeftProperty, null);
                light.BeginAnimation(WidthProperty, null);
                Canvas.SetLeft(light, left);
                light.Width = width;
                return;
            }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            light.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(left, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
            light.BeginAnimation(WidthProperty, new DoubleAnimation(width, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        }
    }

    /// How quick it goes, second by second.
    sealed class Spark : FrameworkElement
    {
        static readonly Brush area;
        static readonly Pen pen = new Pen(Ink.Light, 1.4) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        static Spark()
        {
            area = new LinearGradientBrush(Color.FromArgb(140, 124, 58, 237), Color.FromArgb(0, 124, 58, 237), 90);
            area.Freeze();
            pen.Freeze();
        }
        double[] values = { };
        public void Show(IEnumerable<double> all) { values = all.ToArray(); InvalidateVisual(); }
        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, h = ActualHeight;
            if (values.Length < 2) { d.DrawRectangle(Ink.Line, null, new Rect(0, h - 1.5, w, 1.5)); return; }
            double top = Math.Max(values.Max(), 1), step = w / 39;
            Func<int, Point> at = i => new Point(w - (values.Length - 1 - i) * step, h - 1 - (h - 2.5) * values[i] / top);
            StreamGeometry line = new StreamGeometry(), under = new StreamGeometry();
            using (var c = line.Open()) { c.BeginFigure(at(0), false, false); for (int i = 1; i < values.Length; i++) c.LineTo(at(i), true, true); }
            using (var c = under.Open())
            {
                c.BeginFigure(new Point(at(0).X, h), true, true);
                for (int i = 0; i < values.Length; i++) c.LineTo(at(i), false, false);
                c.LineTo(new Point(w, h), false, false);
            }
            d.DrawGeometry(area, null, under);
            d.DrawGeometry(null, pen, line);
        }
    }
}
