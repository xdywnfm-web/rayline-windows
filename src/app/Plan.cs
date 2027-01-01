using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace Rayline
{
    /// Where things stand, see `Plan` in macos/App/Style.swift. The window is 936 x 624. Between that and
    /// the smallest window everything moves together, in a larger one it grows a little.
    public struct Plan
    {
        public readonly Size Size;
        readonly double t;
        public readonly double Big;
        public Plan(Size size)
        {
            Size = size;
            double k = Math.Min(size.Width / 936, size.Height / 624);
            t = Math.Max(0, Math.Min(1, (k * 936 - 756) / 180));
            Big = Math.Max(1, Math.Min(1.35, k));
        }
        /// A length in the smallest window and in the usual one.
        public double Mix(double small, double usual) { return (small + (usual - small) * t) * Big; }
        public double Y(double small, double usual) { return (Size.Height - Mix(504, 624)) / 2 + Mix(small, usual); }
        public double Right { get { return Size.Width - Mix(36, 48); } }
        public double Column { get { return Mix(360, 420); } }
        public double Left { get { return Right - Column; } }
        public double Edge { get { return Mix(20, 28); } }
        public double Unit { get { return Mix(82, 109); } }
        public Point Core { get { return new Point(Size.Width / 2, Y(189, 238)); } }
        public Point Above { get { return new Point(Size.Width / 2, Y(172, 214)); } }
        public Point Aside { get { return new Point(Left / 2, Size.Height / 2); } }
        public double Words { get { return Y(342, 436); } }
        public double WordsBelowIt { get { return Y(300, 384); } }
        public Point Beside { get { return new Point(Left - 8, Size.Height + 60); } }
    }

    /// Puts every element at an exact place: a point, and which part of the element stands there.
    sealed class Sheet : Panel
    {
        struct Spot { public Func<Plan, Point> At; public double H, V; public Func<Plan, double> Width; }
        readonly Dictionary<UIElement, Spot> spots = new Dictionary<UIElement, Spot>();
        /// 0 is the left or the upper edge, 1 the right or the lower one.
        public void Add(UIElement e, double h, double v, Func<Plan, Point> at, Func<Plan, double> width = null)
        {
            spots[e] = new Spot { At = at, H = h, V = v, Width = width };
            Children.Add(e);
        }
        protected override Size MeasureOverride(Size room)
        {
            var plan = new Plan(room);
            foreach (UIElement e in Children)
                e.Measure(new Size(spots[e].Width == null ? double.PositiveInfinity : spots[e].Width(plan), double.PositiveInfinity));
            return room;
        }
        protected override Size ArrangeOverride(Size room)
        {
            var plan = new Plan(room);
            foreach (UIElement e in Children)
            {
                var s = spots[e];
                var at = s.At(plan);
                double w = s.Width == null ? e.DesiredSize.Width : s.Width(plan), h = e.DesiredSize.Height;
                e.Arrange(new Rect(Math.Round(at.X - s.H * w), Math.Round(at.Y - s.V * h), w, h));
            }
            return room;
        }
    }
}
