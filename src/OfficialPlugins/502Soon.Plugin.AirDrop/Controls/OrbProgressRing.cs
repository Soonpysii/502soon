using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Soon502.Plugin.AirDrop.Controls
{
    public sealed class OrbProgressRing : FrameworkElement
    {
        public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
            nameof(Progress), typeof(double), typeof(OrbProgressRing),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty RingBrushProperty = DependencyProperty.Register(
            nameof(RingBrush), typeof(Brush), typeof(OrbProgressRing),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
            nameof(TrackBrush), typeof(Brush), typeof(OrbProgressRing),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
            nameof(StrokeThickness), typeof(double), typeof(OrbProgressRing),
            new FrameworkPropertyMetadata(3.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty IsIndeterminateProperty = DependencyProperty.Register(
            nameof(IsIndeterminate), typeof(bool), typeof(OrbProgressRing),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnIndeterminateChanged));

        private readonly DispatcherTimer _timer;
        private double _spinAngle;

        public OrbProgressRing()
        {
            IsHitTestVisible = false;
            _timer = new DispatcherTimer(DispatcherPriority.Render);
            _timer.Interval = TimeSpan.FromMilliseconds(40);
            _timer.Tick += OnTimerTick;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        public double Progress
        {
            get => (double)GetValue(ProgressProperty);
            set => SetValue(ProgressProperty, value);
        }

        public Brush RingBrush
        {
            get => (Brush)GetValue(RingBrushProperty);
            set => SetValue(RingBrushProperty, value);
        }

        public Brush TrackBrush
        {
            get => (Brush)GetValue(TrackBrushProperty);
            set => SetValue(TrackBrushProperty, value);
        }

        public double StrokeThickness
        {
            get => (double)GetValue(StrokeThicknessProperty);
            set => SetValue(StrokeThicknessProperty, value);
        }

        public bool IsIndeterminate
        {
            get => (bool)GetValue(IsIndeterminateProperty);
            set => SetValue(IsIndeterminateProperty, value);
        }

        private static void OnIndeterminateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var ring = (OrbProgressRing)d;
            if ((bool)e.NewValue)
            {
                ring._spinAngle = 0;
                if (ring.IsLoaded) ring._timer.Start();
            }
            else
            {
                ring._timer.Stop();
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (IsIndeterminate) _timer.Start();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _timer.Stop();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            _spinAngle = (_spinAngle + 7.5) % 360.0;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 1 || h <= 1) return;
            double thickness = Math.Max(0.5, StrokeThickness);
            double radius = Math.Min(w, h) / 2.0 - thickness / 2.0 - 0.5;
            if (radius <= 0) return;
            var center = new Point(w / 2.0, h / 2.0);
            Brush track = TrackBrush ?? TryFindResource("Soon502.Brush.Border") as Brush ?? Brushes.Gray;
            Brush ring = RingBrush ?? TryFindResource("Soon502.Brush.BrandOrange") as Brush ?? Brushes.Orange;

            var trackPen = new Pen(track, thickness);
            trackPen.Freeze();
            dc.DrawEllipse(null, trackPen, center, radius, radius);

            var ringPen = new Pen(ring, thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            ringPen.Freeze();

            if (IsIndeterminate)
            {
                DrawArc(dc, center, radius, _spinAngle, _spinAngle + 76.0, ringPen);
                return;
            }

            double progress = Math.Max(0.0, Math.Min(1.0, Progress));
            if (progress <= 0.0005) return;
            if (progress >= 0.9995)
            {
                dc.DrawEllipse(null, ringPen, center, radius, radius);
                return;
            }
            double start = -90.0;
            double sweep = 360.0 * progress;
            DrawArc(dc, center, radius, start, start + sweep, ringPen);
        }

        private static void DrawArc(DrawingContext dc, Point center, double radius, double startDeg, double endDeg, Pen pen)
        {
            Point start = PointOnCircle(center, radius, startDeg);
            Point end = PointOnCircle(center, radius, endDeg);
            bool largeArc = Math.Abs(endDeg - startDeg) > 180.0;
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(start, false, false);
                ctx.ArcTo(end, new Size(radius, radius), 0, largeArc, SweepDirection.Clockwise, true, false);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }

        private static Point PointOnCircle(Point center, double radius, double angleDeg)
        {
            double rad = angleDeg * Math.PI / 180.0;
            return new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
        }
    }
}
