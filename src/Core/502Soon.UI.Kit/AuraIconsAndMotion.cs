using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Soon502.Harness.Abstractions;

namespace Soon502.UI.Kit
{
    public sealed class LucideIcon : Viewbox
    {
        public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
            nameof(Icon), typeof(string), typeof(LucideIcon),
            new PropertyMetadata("cpu", OnVisualPropChanged));

        public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
            nameof(Size), typeof(double), typeof(LucideIcon),
            new PropertyMetadata(16.0, OnSizeChanged));

        public static readonly DependencyProperty IconBrushProperty = DependencyProperty.Register(
            nameof(IconBrush), typeof(Brush), typeof(LucideIcon),
            new PropertyMetadata(null, OnVisualPropChanged));

        public static readonly DependencyProperty StrokeWeightProperty = DependencyProperty.Register(
            nameof(StrokeWeight), typeof(double), typeof(LucideIcon),
            new PropertyMetadata(1.7, OnVisualPropChanged));

        public string Icon
        {
            get => (string)GetValue(IconProperty);
            set => SetValue(IconProperty, value);
        }

        public double Size
        {
            get => (double)GetValue(SizeProperty);
            set => SetValue(SizeProperty, value);
        }

        public Brush IconBrush
        {
            get => (Brush)GetValue(IconBrushProperty);
            set => SetValue(IconBrushProperty, value);
        }

        public double StrokeWeight
        {
            get => (double)GetValue(StrokeWeightProperty);
            set => SetValue(StrokeWeightProperty, value);
        }

        private readonly Canvas _canvas;

        public LucideIcon()
        {
            Stretch = Stretch.Uniform;
            Width = 16;
            Height = 16;
            VerticalAlignment = VerticalAlignment.Center;
            HorizontalAlignment = HorizontalAlignment.Center;

            _canvas = new Canvas { Width = 24, Height = 24 };
            Child = _canvas;
            RenderIcon();
        }

        private static void OnSizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is LucideIcon ic && e.NewValue is double s)
            {
                ic.Width = s;
                ic.Height = s;
            }
        }

        private static void OnVisualPropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is LucideIcon ic) ic.RenderIcon();
        }

        private void RenderIcon()
        {
            _canvas.Children.Clear();
            string key = NormalizeKey(Icon);

            void AddPath(string d)
            {
                var p = new Path
                {
                    Data = Geometry.Parse(d),
                    StrokeThickness = StrokeWeight,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
                ApplyStroke(p);
                _canvas.Children.Add(p);
            }

            void AddCircle(double cx, double cy, double r)
            {
                var el = new Ellipse
                {
                    Width = r * 2,
                    Height = r * 2,
                    StrokeThickness = StrokeWeight
                };
                Canvas.SetLeft(el, cx - r);
                Canvas.SetTop(el, cy - r);
                ApplyStroke(el);
                _canvas.Children.Add(el);
            }

            void AddRect(double x, double y, double w, double h, double rx = 0)
            {
                var rect = new Rectangle
                {
                    Width = w,
                    Height = h,
                    RadiusX = rx,
                    RadiusY = rx,
                    StrokeThickness = StrokeWeight,
                    StrokeLineJoin = PenLineJoin.Round
                };
                Canvas.SetLeft(rect, x);
                Canvas.SetTop(rect, y);
                ApplyStroke(rect);
                _canvas.Children.Add(rect);
            }

            void AddLine(double x1, double y1, double x2, double y2)
            {
                var ln = new Line
                {
                    X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                    StrokeThickness = StrokeWeight,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                ApplyStroke(ln);
                _canvas.Children.Add(ln);
            }

            void AddDot(double cx, double cy, double r = 0.85)
            {
                var el = new Ellipse
                {
                    Width = r * 2,
                    Height = r * 2
                };
                Canvas.SetLeft(el, cx - r);
                Canvas.SetTop(el, cy - r);
                if (IconBrush != null)
                    el.Fill = IconBrush;
                else
                    el.SetResourceReference(Shape.FillProperty, "Soon502.Brush.TextSecondary");
                _canvas.Children.Add(el);
            }

            switch (key)
            {
                case "moon":
                    AddPath("M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79z");
                    break;

                case "sun":
                    AddCircle(12, 12, 4.2);
                    AddLine(12, 2, 12, 4.5); AddLine(12, 19.5, 12, 22);
                    AddLine(2, 12, 4.5, 12); AddLine(19.5, 12, 22, 12);
                    AddLine(4.93, 4.93, 6.7, 6.7); AddLine(17.3, 17.3, 19.07, 19.07);
                    AddLine(19.07, 4.93, 17.3, 6.7); AddLine(6.7, 17.3, 4.93, 19.07);
                    break;

                case "cable":
                    AddPath("M4.2 5.5h15.6a2.2 2.2 0 0 1 2.15 2.7l-1.25 6A2.6 2.6 0 0 1 18.15 16.5H5.85a2.6 2.6 0 0 1-2.55-2.3l-1.25-6A2.2 2.2 0 0 1 4.2 5.5z");
                    AddDot(8.0, 9.5, 1.0);
                    AddDot(12.0, 9.5, 1.0);
                    AddDot(16.0, 9.5, 1.0);
                    AddDot(10.0, 13.0, 1.0);
                    AddDot(14.0, 13.0, 1.0);
                    break;

                case "ethernet-port":
                    AddPath("M4.5 3.5h15a2 2 0 0 1 2 2v9.2a2 2 0 0 1-2 2h-1.8l-1 1.9a1.8 1.8 0 0 1-1.6 1H8.9a1.8 1.8 0 0 1-1.6-1l-1-1.9H4.5a2 2 0 0 1-2-2V5.5a2 2 0 0 1 2-2z");
                    AddLine(7.5, 7.6, 7.5, 11.2);
                    AddLine(10.5, 7.6, 10.5, 11.2);
                    AddLine(13.5, 7.6, 13.5, 11.2);
                    AddLine(16.5, 7.6, 16.5, 11.2);
                    break;

                case "radar":
                    AddCircle(12, 12, 9.5);
                    AddPath("M16.8 12a4.8 4.8 0 1 1-4.8-4.8");
                    AddDot(12, 12, 1.3);
                    AddLine(12, 12, 18.6, 5.4);
                    break;

                case "globe":
                    AddCircle(12, 12, 9.5);
                    AddPath("M12 2.5a14 14 0 0 0 0 19 14 14 0 0 0 0-19");
                    AddLine(2.8, 12, 21.2, 12);
                    break;

                case "network":
                    AddRect(8.5, 2.5, 7, 5.2, 1.4);
                    AddRect(2.5, 16.2, 7, 5.2, 1.4);
                    AddRect(14.5, 16.2, 7, 5.2, 1.4);
                    AddLine(12, 7.7, 12, 12);
                    AddPath("M6 16.2v-2.6A1.6 1.6 0 0 1 7.6 12h8.8a1.6 1.6 0 0 1 1.6 1.6v2.6");
                    break;

                case "layers":
                    AddPath("M12 3 2.8 7.8 12 12.6 21.2 7.8 12 3z");
                    AddPath("M2.8 12.2 12 17l9.2-4.8");
                    AddPath("M2.8 16.6 12 21.4l9.2-4.8");
                    break;

                case "server":
                    AddRect(2.8, 3.2, 18.4, 7.2, 2);
                    AddRect(2.8, 13.6, 18.4, 7.2, 2);
                    AddDot(6.8, 6.8, 1.0);
                    AddDot(6.8, 17.2, 1.0);
                    AddLine(13.5, 6.8, 17.5, 6.8);
                    AddLine(13.5, 17.2, 17.5, 17.2);
                    break;

                case "activity":
                    AddPath("M2.5 12h3.8l2.5-6.5 4.2 13 2.5-6.5h6");
                    break;

                case "blocks":
                    AddPath("M10 21.2V7.2a1 1 0 0 0-1-1H4.5a2 2 0 0 0-2 2v11a2 2 0 0 0 2 2h11a2 2 0 0 0 2-2V15a1 1 0 0 0-1-1H2.5");
                    AddRect(14, 2.8, 7.5, 7.5, 1.5);
                    break;

                case "package":
                    AddPath("M11 21.2a2 2 0 0 0 2 0l7-4a2 2 0 0 0 1-1.74V8.54a2 2 0 0 0-1-1.74l-7-4a2 2 0 0 0-2 0l-7 4a2 2 0 0 0-1 1.74v6.92a2 2 0 0 0 1 1.74z");
                    AddLine(12, 21.5, 12, 12);
                    AddPath("M3.3 7.4 12 12l8.7-4.6");
                    break;

                case "plus":
                    AddLine(5, 12, 19, 12);
                    AddLine(12, 5, 12, 19);
                    break;

                case "circle-plus":
                    AddCircle(12, 12, 9.5);
                    AddLine(8, 12, 16, 12);
                    AddLine(12, 8, 12, 16);
                    break;

                case "settings":
                    AddPath("M9.7 4.1a2.3 2.3 0 0 1 4.6 0 2.3 2.3 0 0 0 3.3 1.9 2.3 2.3 0 0 1 2.3 4 2.3 2.3 0 0 0 0 3.9 2.3 2.3 0 0 1-2.3 4 2.3 2.3 0 0 0-3.3 1.9 2.3 2.3 0 0 1-4.6 0 2.3 2.3 0 0 0-3.3-1.9 2.3 2.3 0 0 1-2.3-4 2.3 2.3 0 0 0 0-3.9 2.3 2.3 0 0 1 2.3-4 2.3 2.3 0 0 0 3.3-1.9");
                    AddCircle(12, 12, 3.1);
                    break;

                case "sliders-horizontal":
                    AddLine(3, 6, 9, 6); AddLine(15, 6, 21, 6); AddCircle(12, 6, 2.4);
                    AddLine(3, 12, 6, 12); AddLine(12, 12, 21, 12); AddCircle(9, 12, 2.4);
                    AddLine(3, 18, 13, 18); AddLine(19, 18, 21, 18); AddCircle(16, 18, 2.4);
                    break;

                case "info":
                    AddCircle(12, 12, 9.5);
                    AddLine(12, 16.2, 12, 11.4);
                    AddDot(12, 8.0, 1.0);
                    break;

                case "layout-grid":
                    AddRect(3, 3, 7.4, 7.4, 1.5);
                    AddRect(13.6, 3, 7.4, 7.4, 1.5);
                    AddRect(13.6, 13.6, 7.4, 7.4, 1.5);
                    AddRect(3, 13.6, 7.4, 7.4, 1.5);
                    break;

                case "panel-left":
                    AddRect(3, 3, 18, 18, 2.4);
                    AddLine(9.2, 3, 9.2, 21);
                    break;

                case "arrow-left":
                    AddPath("M11.5 19 4.5 12l7-7");
                    AddLine(19.5, 12, 4.8, 12);
                    break;

                case "help-circle":
                case "circle-question-mark":
                    AddCircle(12, 12, 9.5);
                    AddPath("M9.2 9.4a2.9 2.6 0 0 1 5.6 0c0 1.8-1.9 2-2.8 3.4");
                    AddDot(12, 16.4, 1.0);
                    break;

                case "palette":
                    AddPath("M12 21.5a9.5 9.5 0 1 1 9.5-9.5 4.6 4.6 0 0 1-4.6 4.6h-2a1.7 1.7 0 0 0-1.3 2.8l.25.35a1.6 1.6 0 0 1-1.65 1.75z");
                    AddDot(8.8, 7.8, 1.05);
                    AddDot(14.4, 7.2, 1.05);
                    AddDot(17.0, 11.2, 1.05);
                    AddDot(7.2, 12.8, 1.05);
                    break;

                case "folder-open":
                    AddPath("M5 14.5 6.6 10.8A2 2 0 0 1 8.45 9.5H20a2 2 0 0 1 1.92 2.55l-1.5 5.8A2 2 0 0 1 18.48 19.5H4.5a2 2 0 0 1-2-2V5.8a2 2 0 0 1 2-2h4a2 2 0 0 1 1.6.85l.8 1.15a2 2 0 0 0 1.6.85h5.5a2 2 0 0 1 2 2V9.5");
                    break;

                case "trash":
                    AddLine(9.8, 10.5, 9.8, 17);
                    AddLine(14.2, 10.5, 14.2, 17);
                    AddPath("M19 6.5V19a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6.5");
                    AddLine(3, 6.5, 21, 6.5);
                    AddPath("M8.5 6.5V4.5a1.8 1.8 0 0 1 1.8-1.8h3.4a1.8 1.8 0 0 1 1.8 1.8v2");
                    break;

                case "refresh-cw":
                    AddPath("M3.4 12a8.6 8.6 0 0 1 14.8-5.9L20.6 8.5");
                    AddPath("M20.6 3.5v5h-5");
                    AddPath("M20.6 12a8.6 8.6 0 0 1-14.8 5.9L3.4 15.5");
                    AddPath("M3.4 20.5v-5h5");
                    break;

                case "circle-arrow-up":
                    AddCircle(12, 12, 9.5);
                    AddPath("M16 12 12 8l-4 4");
                    AddLine(12, 16, 12, 8.2);
                    break;

                case "win-min":
                    AddLine(2, 12, 22, 12);
                    break;

                case "win-max":
                    AddRect(3, 3, 18, 18, 1.8);
                    break;

                case "win-restore":
                    AddRect(2.5, 6.2, 14.5, 14.5, 1.8);
                    AddPath("M6.5 6.2V4.3A1.8 1.8 0 0 1 8.3 2.5h11.4a1.8 1.8 0 0 1 1.8 1.8v11.4a1.8 1.8 0 0 1-1.8 1.8H17");
                    break;

                case "win-close":
                case "x":
                    AddLine(3.2, 3.2, 20.8, 20.8);
                    AddLine(20.8, 3.2, 3.2, 20.8);
                    break;

                case "cpu":
                default:
                    AddLine(9, 2, 9, 4.5); AddLine(15, 2, 15, 4.5);
                    AddLine(9, 19.5, 9, 22); AddLine(15, 19.5, 15, 22);
                    AddLine(2, 9, 4.5, 9); AddLine(2, 15, 4.5, 15);
                    AddLine(19.5, 9, 22, 9); AddLine(19.5, 15, 22, 15);
                    AddRect(4.5, 4.5, 15, 15, 2.2);
                    AddRect(8.5, 8.5, 7, 7, 1.2);
                    break;
            }
        }

        private void ApplyStroke(Shape shape)
        {
            if (IconBrush != null)
                shape.Stroke = IconBrush;
            else
                shape.SetResourceReference(Shape.StrokeProperty, "Soon502.Brush.TextSecondary");
        }

        private static string NormalizeKey(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "package";
            var k = raw.Trim().ToLowerInvariant();
            if (k == "moon" || k == "sun" || k == "cable" || k == "ethernet-port" || k == "radar" ||
                k == "globe" || k == "network" || k == "layers" || k == "server" || k == "activity" || k == "blocks" || k == "package" ||
                k == "plus" || k == "circle-plus" || k == "settings" || k == "sliders-horizontal" || k == "info" || k == "layout-grid" ||
                k == "panel-left" || k == "arrow-left" || k == "help-circle" || k == "circle-question-mark" ||
                k == "palette" || k == "folder-open" || k == "trash" || k == "refresh-cw" || k == "circle-arrow-up" ||
                k == "win-min" || k == "win-max" || k == "win-restore" || k == "win-close" || k == "x" || k == "cpu")
                return k;
            return "package";
        }
    }

    public static class AuraIcons
    {
        public static FrameworkElement CreateIcon(string key, double size = 16, Brush stroke = null)
        {
            return new LucideIcon
            {
                Icon = key,
                Size = size,
                IconBrush = stroke
            };
        }
    }

    public static class AuraMotion
    {
        public static void AnimateEntrance(UIElement element, double slideY = 10, int durationMs = 220)
        {
            if (element == null) return;
            var group = new TransformGroup();
            var translate = new TranslateTransform(0, slideY);
            var scale = new ScaleTransform(0.988, 0.988);
            group.Children.Add(scale);
            group.Children.Add(translate);

            element.RenderTransformOrigin = new Point(0.5, 0.5);
            element.RenderTransform = group;
            element.Opacity = 0;

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(durationMs);

            element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(slideY, 0, dur) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.988, 1, dur) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.988, 1, dur) { EasingFunction = ease });
        }

        public static void AnimateExit(UIElement element, Action onCompleted, int durationMs = 150)
        {
            if (element == null) { onCompleted?.Invoke(); return; }
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var dur = TimeSpan.FromMilliseconds(durationMs);

            var fade = new DoubleAnimation(element.Opacity, 0, dur) { EasingFunction = ease };
            fade.Completed += (s, e) => onCompleted?.Invoke();
            element.BeginAnimation(UIElement.OpacityProperty, fade);

            var scale = new ScaleTransform(1, 1);
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            element.RenderTransform = scale;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0.96, dur) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 0.96, dur) { EasingFunction = ease });
        }
    }

    public sealed class PulseStatusDot : Grid
    {
        public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
            nameof(Status), typeof(PaneHealthStatus), typeof(PulseStatusDot),
            new PropertyMetadata(PaneHealthStatus.Idle, OnStatusChanged));

        public PaneHealthStatus Status
        {
            get => (PaneHealthStatus)GetValue(StatusProperty);
            set => SetValue(StatusProperty, value);
        }

        private readonly Ellipse _ripple;
        private readonly Ellipse _core;
        private readonly ScaleTransform _rippleScale = new ScaleTransform(1, 1);
        private Storyboard _pulseStoryboard;

        public PulseStatusDot()
        {
            Width = 14;
            Height = 14;
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Center;

            _ripple = new Ellipse
            {
                Width = 8,
                Height = 8,
                Opacity = 0,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _rippleScale
            };

            _core = new Ellipse { Width = 8, Height = 8 };

            Children.Add(_ripple);
            Children.Add(_core);
            UpdateVisual(PaneHealthStatus.Idle);
            Unloaded += (s, e) => StopPulse();
            Loaded += (s, e) => UpdateVisual(Status);
        }

        private static void OnStatusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is PulseStatusDot dot) dot.UpdateVisual((PaneHealthStatus)e.NewValue);
        }

        private void UpdateVisual(PaneHealthStatus status)
        {
            string brushKey;
            bool shouldPulse = false;
            double cycleSeconds = 1.8;

            switch (status)
            {
                case PaneHealthStatus.Connected:
                    brushKey = "Soon502.Brush.Success"; shouldPulse = true; cycleSeconds = 1.9; break;
                case PaneHealthStatus.Reconnecting:
                case PaneHealthStatus.Warning:
                    brushKey = "Soon502.Brush.Warning"; shouldPulse = true; cycleSeconds = 1.05; break;
                case PaneHealthStatus.Faulted:
                    brushKey = "Soon502.Brush.Danger"; shouldPulse = true; cycleSeconds = 0.9; break;
                default:
                    brushKey = "Soon502.Brush.TextMuted"; break;
            }

            _core.SetResourceReference(Shape.FillProperty, brushKey);
            _ripple.SetResourceReference(Shape.FillProperty, brushKey);

            StopPulse();
            if (shouldPulse) StartPulse(cycleSeconds);
        }

        private void StartPulse(double seconds)
        {
            var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
            var dur = TimeSpan.FromSeconds(seconds);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            var sx = new DoubleAnimation(1.0, 2.35, dur) { EasingFunction = ease };
            var sy = new DoubleAnimation(1.0, 2.35, dur) { EasingFunction = ease };
            var op = new DoubleAnimation(0.58, 0.0, dur) { EasingFunction = ease };

            Storyboard.SetTarget(sx, _ripple);
            Storyboard.SetTargetProperty(sx, new PropertyPath("(UIElement.RenderTransform).(ScaleTransform.ScaleX)"));
            Storyboard.SetTarget(sy, _ripple);
            Storyboard.SetTargetProperty(sy, new PropertyPath("(UIElement.RenderTransform).(ScaleTransform.ScaleY)"));
            Storyboard.SetTarget(op, _ripple);
            Storyboard.SetTargetProperty(op, new PropertyPath(UIElement.OpacityProperty));

            sb.Children.Add(sx);
            sb.Children.Add(sy);
            sb.Children.Add(op);
            _pulseStoryboard = sb;
            sb.Begin();
        }

        private void StopPulse()
        {
            if (_pulseStoryboard != null) { _pulseStoryboard.Stop(); _pulseStoryboard = null; }
            _ripple.Opacity = 0;
            _rippleScale.ScaleX = 1;
            _rippleScale.ScaleY = 1;
        }
    }

    public sealed class LiveStatusPill : Border
    {
        public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
            nameof(Status), typeof(PaneHealthStatus), typeof(LiveStatusPill),
            new PropertyMetadata(PaneHealthStatus.Idle, OnPropsChanged));

        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
            nameof(Text), typeof(string), typeof(LiveStatusPill),
            new PropertyMetadata("就绪", OnPropsChanged));

        public PaneHealthStatus Status
        {
            get => (PaneHealthStatus)GetValue(StatusProperty);
            set => SetValue(StatusProperty, value);
        }

        public string Text
        {
            get => (string)GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        private readonly PulseStatusDot _dot;
        private readonly TextBlock _label;

        public LiveStatusPill()
        {
            CornerRadius = new CornerRadius(11);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(8, 3, 10, 3);
            VerticalAlignment = VerticalAlignment.Center;
            HorizontalAlignment = HorizontalAlignment.Left;
            SnapsToDevicePixels = true;

            _dot = new PulseStatusDot { Margin = new Thickness(0, 0, 5, 0) };
            _label = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _label.SetResourceReference(TextBlock.FontFamilyProperty, "Soon502.Font.UI");

            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(_dot);
            sp.Children.Add(_label);
            Child = sp;

            ApplyState();
            Loaded += (s, e) => ApplyState();
        }

        private static void OnPropsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is LiveStatusPill pill) pill.ApplyState();
        }

        private void ApplyState()
        {
            _dot.Status = Status;
            _label.Text = Text ?? string.Empty;

            switch (Status)
            {
                case PaneHealthStatus.Connected:
                    Background = new SolidColorBrush(Color.FromArgb(24, 16, 185, 129));
                    BorderBrush = new SolidColorBrush(Color.FromArgb(88, 16, 185, 129));
                    _label.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.Success");
                    break;
                case PaneHealthStatus.Reconnecting:
                case PaneHealthStatus.Warning:
                    Background = new SolidColorBrush(Color.FromArgb(26, 245, 158, 11));
                    BorderBrush = new SolidColorBrush(Color.FromArgb(92, 245, 158, 11));
                    _label.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.Warning");
                    break;
                case PaneHealthStatus.Faulted:
                    Background = new SolidColorBrush(Color.FromArgb(24, 239, 68, 68));
                    BorderBrush = new SolidColorBrush(Color.FromArgb(92, 239, 68, 68));
                    _label.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.Danger");
                    break;
                default:
                    SetResourceReference(BackgroundProperty, "Soon502.Brush.SurfaceElevated");
                    SetResourceReference(BorderBrushProperty, "Soon502.Brush.Border");
                    _label.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.TextMuted");
                    break;
            }
        }
    }
}
