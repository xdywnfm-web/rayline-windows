using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace Rayline
{
    /// What the figure says about the proxy.
    public enum Scene
    {
        /// Off: all threads lie together in one thin ring around the button.
        Calm,
        /// Something is going on: the ring begins to open.
        Sweep,
        /// On: it is open, particles run along the threads.
        Wave,
        /// Trouble: the threads are torn, some of them are orange.
        Torn,
    }
    /// What stands on the button. The numbers are those of cloud.hlsl.
    public enum Mark { Power, Plus, Arrow, Check, Cross }

    /// Where the figure wants to be, in units of WPF.
    public struct Pose
    {
        public Scene Scene;
        public Point Centre;
        /// To the right of it and below it there are words, so nothing shines there.
        public Point Limit;
        public double Radius;
        public bool Dim;
        /// The ring is as far open as this, if it is not negative.
        public double Bloom;
        /// The button: its radius, and whether it is the one thing to do here.
        public double Hub;
        public bool Bright, Busy;
        public Mark Mark;
        /// 0 to 1 around the button, negative without it.
        public double Progress;
    }

    /// The figure of the window with the button in its middle. It has a thread of its own that draws one
    /// picture for every turn of the monitor, whatever the window does meanwhile. The button belongs to
    /// the same picture, so both of them always move together.
    public sealed class Cloud
    {
        struct Frame { public double X, Y, LimitX, LimitY, Radius, Hub; }
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        // What the window says.
        Pose goal = new Pose { Bloom = -1, Progress = -1 };
        int width, height, change;
        double dpi = 1, shiftX, shiftY;
        bool seen, active, hover, press, ending, beat;
        double pointX, pointY, pointZ;
        IntPtr window;
        Thread thread;

        /// The window has to exist already.
        public void Start(IntPtr handle)
        {
            if (thread != null) return;
            window = handle;
            thread = new Thread(Run) { IsBackground = true, Name = "figure", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }
        public void Stop() { ending = true; wake.Set(); if (thread != null) thread.Join(1500); }

        /// `shift` is where the place of all these points lies in the window.
        public void Show(Pose pose, Size room, Point shift, double scale)
        {
            lock (gate)
            {
                goal = pose;
                (width, height, dpi, shiftX, shiftY) = ((int)Math.Round((room.Width + 2 * shift.X) * scale), (int)Math.Round((room.Height + 2 * shift.Y) * scale), scale, shift.X, shift.Y);
                change++;
            }
            wake.Set();
        }
        public void See(bool isSeen, bool isActive) { lock (gate) { seen = isSeen; active = isActive; change++; } wake.Set(); }
        public void Touch(bool over, bool down) { lock (gate) { hover = over; press = down; change++; } wake.Set(); }
        /// A second with traffic.
        public void Beat() { lock (gate) beat = true; }
        public void Point(Point p)
        {
            lock (gate)
            {
                double r = Math.Max(1, goal.Radius), x = (p.X - goal.Centre.X) / r, y = (p.Y - goal.Centre.Y) / r;
                pointX = Math.Max(-1.6, Math.Min(1.6, x));
                pointY = Math.Max(-1.6, Math.Min(1.6, -y));
                pointZ = Math.Max(0, Math.Min(1, (2.4 - Math.Sqrt(x * x + y * y)) / 1.2)) * (goal.Dim ? 0.55 : 1);
            }
        }
        public void PointerGone() { lock (gate) pointZ = 0; }

        // MARK: the thread

        Painter painter;
        Frame now, speed;
        bool first = true;
        double bloom = 0.085, bloomSpeed, busy, on, bad, fade = 1, turn = 0.6, wave = 0.8, sweep = 0.42, loose = 1, flash = 1, rush, pulse, born = -1;
        double eyeX, eyeY, eyeZ, over, down, bright, mix = 1, progress, spinning, spinAt, there;
        Mark markA, markB;
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        double last, looked = -10;
        int refresh = 60, drawn = -1, rested;
        bool calm, saving, measured;

        /// For the measurements: seconds between the last pictures.
        internal readonly Queue<double> Times = new Queue<double>();
        internal int Refresh { get { return refresh; } }

        void Run()
        {
            while (!ending)
            {
                Pose g;
                int w, h, version;
                double scale, sx, sy, px, py, pz;
                bool isSeen, isActive, isOver, isDown, hasBeat;
                lock (gate)
                {
                    (g, w, h, version, scale, sx, sy) = (goal, width, height, change, dpi, shiftX, shiftY);
                    (isSeen, isActive, isOver, isDown, hasBeat) = (seen, active, hover, press, beat);
                    (px, py, pz) = (pointX, pointY, pointZ);
                    beat = false;
                }
                double t = clock.Elapsed.TotalSeconds;
                if (!isSeen || w < 40 || h < 40) { wake.WaitOne(1000); last = clock.Elapsed.TotalSeconds; continue; }
                if (t - looked > 1) { Look(); looked = t; }
                if (IsCloaked()) { wake.WaitOne(300); last = clock.Elapsed.TotalSeconds; continue; }
                // Nothing moves by itself then, and nothing has changed.
                if (version != drawn) rested = 0;
                if (calm && rested > 60) { wake.WaitOne(1000); last = clock.Elapsed.TotalSeconds; continue; }
                try
                {
                    if (painter == null) painter = new Painter(window, w, h);
                    painter.Wait();
                    t = clock.Elapsed.TotalSeconds;
                    double dt = Math.Min(0.05, t - last);
                    lock (Times) { Times.Enqueue(t - last); if (Times.Count > 4000) Times.Dequeue(); }
                    last = t;
                    if (hasBeat) { pulse = 1; if (g.Scene == Scene.Wave && !calm) flash = 0; }
                    Step(g, dt, t, isOver, isDown, px, py, pz);
                    drawn = version;
                    rested++;
                    painter.Paint(Picture(scale, sx, sy), w, h, Turns(isActive));
                }
                catch (Exception error) when (!(error is ThreadAbortException))
                {
                    // The driver was updated, or another card has taken over.
                    Log.Note("no picture: " + error.GetType().Name + " " + error.HResult.ToString("x8"));
                    if (painter != null) painter.Dispose();
                    painter = null;
                    wake.WaitOne(1500);
                    last = clock.Elapsed.TotalSeconds;
                }
            }
            if (painter != null) painter.Dispose();
            painter = null;
        }
        /// How many turns of the monitor one picture stays: one where somebody works with the window. Beside
        /// other windows and on a battery about 60 in a second are enough.
        int Turns(bool isActive)
        {
            if (painter.IsSlow) return Math.Max(2, Math.Min(4, refresh / 30));
            if (isActive && !saving) return 1;
            return Math.Max(1, Math.Min(4, refresh / 60));
        }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr monitor, byte[] info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int mode, byte[] settings);
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(byte[] status);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int kind, out int value, int size);
        public static int RefreshOf(IntPtr window)
        {
            // MONITORINFOEXW has the name at 40, DEVMODEW its size at 68 and the frequency at 184.
            var info = new byte[104];
            BitConverter.GetBytes(104).CopyTo(info, 0);
            if (!GetMonitorInfoW(MonitorFromWindow(window, 2), info)) return 60;
            var mode = new byte[220];
            BitConverter.GetBytes((short)220).CopyTo(mode, 68);
            if (!EnumDisplaySettingsW(System.Text.Encoding.Unicode.GetString(info, 40, 64).Split('\0')[0], -1, mode)) return 60;
            int f = BitConverter.ToInt32(mode, 184);
            return f < 24 || f > 1000 ? 60 : f;
        }
        void Look()
        {
            refresh = RefreshOf(window);
            var power = new byte[12];
            bool known = GetSystemPowerStatus(power);
            // On a battery, and the battery saver.
            saving = known && power[0] == 0;
            calm = !SystemParameters.ClientAreaAnimation || known && power[3] == 1;
        }
        /// On another desktop of Windows.
        bool IsCloaked() { int cloaked; return DwmGetWindowAttribute(window, 14, out cloaked, 4) == 0 && cloaked != 0; }

        /// Begins and ends softly, and never goes further than the goal.
        static void Go(ref double x, ref double v, double to, double quick, double dt)
        {
            double d = x - to, e = Math.Exp(-quick * dt), s = (v + quick * d) * dt;
            x = to + (d + s) * e;
            v = (v - quick * s) * e;
        }
        static void Near(ref double x, double to, double dt, double time) { x += (to - x) * (1 - Math.Exp(-dt / time)); }

        void Step(Pose g, double dt, double t, bool isOver, bool isDown, double px, double py, double pz)
        {
            double wanted = g.Bloom >= 0 ? g.Bloom : g.Scene == Scene.Calm ? 0.085 : g.Scene == Scene.Sweep ? 0.40 : g.Scene == Scene.Wave ? 1 : 0.72;
            if (first || calm)
            {
                now = new Frame { X = g.Centre.X, Y = g.Centre.Y, LimitX = g.Limit.X, LimitY = g.Limit.Y, Radius = g.Radius, Hub = g.Hub };
                speed = new Frame();
                (bloom, bloomSpeed) = (wanted, 0);
                if (first) { markA = markB = g.Mark; bright = g.Bright ? 1 : 0; fade = g.Dim ? 0.55 : 1; progress = Math.Max(0, g.Progress); }
                first = false;
            }
            const double quick = 15;
            Go(ref now.X, ref speed.X, g.Centre.X, quick, dt);
            Go(ref now.Y, ref speed.Y, g.Centre.Y, quick, dt);
            Go(ref now.LimitX, ref speed.LimitX, g.Limit.X, quick, dt);
            Go(ref now.LimitY, ref speed.LimitY, g.Limit.Y, quick, dt);
            Go(ref now.Radius, ref speed.Radius, g.Radius, quick, dt);
            Go(ref now.Hub, ref speed.Hub, g.Hub, quick, dt);
            Near(ref busy, g.Scene == Scene.Sweep ? 1 : 0, dt, 0.19);
            Near(ref on, g.Scene == Scene.Wave ? 1 : 0, dt, 0.19);
            Near(ref bad, g.Scene == Scene.Torn ? 1 : 0, dt, 0.19);
            Near(ref fade, g.Dim ? 0.55 : 1, dt, 0.16);
            Near(ref over, isOver ? 1 : 0, dt, 0.06);
            Near(ref down, isDown ? 1 : 0, dt, 0.04);
            Near(ref bright, g.Bright ? 1 : 0, dt, 0.13);
            Near(ref spinning, g.Busy ? 1 : 0, dt, 0.16);
            measured = g.Progress >= 0;
            Near(ref progress, Math.Max(0, g.Progress), dt, 0.12);
            if (g.Mark != markB && mix >= 1) { markA = markB; markB = g.Mark; mix = 0; }
            mix = calm ? 1 : Math.Min(1, mix + dt / 0.30);
            if (calm) { (loose, flash, there) = (0, 1, 1); (eyeX, eyeY, eyeZ) = (0, 0, 0); return; }

            pulse *= Math.Exp(-dt / 1.1);
            // The ring opens like a spring, a little further than it stays.
            for (double left = dt; left > 1e-9; left -= 0.008)
            {
                double s = Math.Min(0.008, left);
                bloomSpeed += (34 * (wanted - bloom) - 8.2 * bloomSpeed) * s;
                bloom += bloomSpeed * s;
            }
            const double round = 1000 * 2 * Math.PI;
            turn = (turn + dt * 0.42) % round;
            wave = (wave + dt * (1.5 + 1.1 * on + 1.8 * rush)) % round;
            sweep = (sweep + dt * 0.62) % 1;
            spinAt = (spinAt + dt * 0.85) % 1;
            if (born < 0) born = t;
            double rest = Math.Max(0, 1 - (t - born) / 1.7);
            loose = rest * rest * (3 - 2 * rest);
            double come = Math.Max(0, 1 - (t - born) / 0.55);
            there = 1 - come * come * come;
            flash = Math.Min(1, flash + dt / 0.95);
            Near(ref rush, pulse, dt, 0.25);
            Near(ref eyeX, px, dt, 0.14);
            Near(ref eyeY, py, dt, 0.14);
            Near(ref eyeZ, pz, dt, 0.14);
        }
        Uniforms Picture(double k, double sx, double sy)
        {
            return new Uniforms
            {
                CentreX = (float)((now.X + sx) * k), CentreY = (float)((now.Y + sy) * k),
                LimitX = (float)((now.LimitX + sx) * k), LimitY = (float)((now.LimitY + sy) * k),
                EyeX = (float)eyeX, EyeY = (float)eyeY, EyeZ = (float)eyeZ,
                Unit = (float)(now.Radius * k), Bloom = (float)bloom, Busy = (float)busy, On = (float)on,
                Bad = (float)bad, Turn = (float)turn, Wave = (float)wave, Sweep = (float)sweep, Fade = (float)fade,
                Loose = (float)loose, Flash = (float)flash, Rush = (float)rush, Tilt = 0.45f, Roll = -0.25f, Thick = 0.62f,
                Threads = 156, Pieces = 180, Dust = 44,
                Hub = (float)(now.Hub * k), Hover = (float)over, Press = (float)down, Bright = (float)bright,
                SignA = (float)markA, SignB = (float)markB, SignMix = (float)mix, Progress = measured ? (float)progress : -1,
                Spin = (float)spinning, There = (float)there, SpinAt = (float)spinAt,
            };
        }
    }
}
