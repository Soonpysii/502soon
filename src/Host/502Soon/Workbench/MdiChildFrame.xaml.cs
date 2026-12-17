using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace Soon502.Host.Workbench
{
    public enum MdiSnapZone
    {
        None = 0,
        LeftHalf = 1,
        RightHalf = 2,
        TopLeft = 3,
        TopRight = 4,
        BottomLeft = 5,
        BottomRight = 6,
        Maximize = 7
    }

    public partial class MdiChildFrame : UserControl
    {
        private bool _dragging;
        private Point _dragStartInCanvas;
        private Point _originPos;
        private Rect _restoreBounds;

        public WorkspacePaneSession Session { get; }
        public Canvas HostCanvas { get; }

        public event Action<MdiChildFrame> Activated;
        public event Action<MdiChildFrame> CloseRequested;
        public event Action<MdiChildFrame> MinimizeRequested;
        public event Action<MdiChildFrame, MdiSnapZone> SnapPreviewChanged;
        public event Action<MdiChildFrame, MdiSnapZone> SnapCommitted;

        public MdiChildFrame(WorkspacePaneSession session, Canvas hostCanvas)
        {
            InitializeComponent();
            Session = session;
            HostCanvas = hostCanvas;
            DataContext = session;

            MinWidth = 220;
            MinHeight = 150;
            ApplyBounds(session.FloatingBounds);

            PreviewMouseDown += (s, e) => Activated?.Invoke(this);
        }

        public void AttachContent(UIElement content) => ViewHost.Content = content;
        public void DetachContent() => ViewHost.Content = null;

        public void SetFocusVisual(bool active)
        {
            Session.IsActive = active;
            FrameBorder.SetResourceReference(
                Border.BorderBrushProperty,
                active ? "Soon502.Brush.BrandOrangeBorder" : "Soon502.Brush.BorderStrong");
            FrameBorder.BorderThickness = active ? new Thickness(1.35) : new Thickness(1);
        }

        public void ApplyBounds(Rect rect)
        {
            BeginAnimation(Canvas.LeftProperty, null);
            BeginAnimation(Canvas.TopProperty, null);
            BeginAnimation(WidthProperty, null);
            BeginAnimation(HeightProperty, null);

            double w = Math.Max(MinWidth, rect.Width);
            double h = Math.Max(MinHeight, rect.Height);
            double x = Math.Max(0, rect.X);
            double y = Math.Max(0, rect.Y);

            Width = w;
            Height = h;
            Canvas.SetLeft(this, x);
            Canvas.SetTop(this, y);
            Session.FloatingBounds = new Rect(x, y, w, h);
        }

        public void AnimateBoundsTo(Rect target, int durationMs = 270)
        {
            double tx = Math.Max(0, target.X);
            double ty = Math.Max(0, target.Y);
            double tw = Math.Max(MinWidth, target.Width);
            double th = Math.Max(MinHeight, target.Height);

            double curX = double.IsNaN(Canvas.GetLeft(this)) ? tx : Canvas.GetLeft(this);
            double curY = double.IsNaN(Canvas.GetTop(this)) ? ty : Canvas.GetTop(this);
            double curW = double.IsNaN(Width) || Width <= 0 ? tw : Width;
            double curH = double.IsNaN(Height) || Height <= 0 ? th : Height;

            var dur = TimeSpan.FromMilliseconds(durationMs);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            var ax = new DoubleAnimation(curX, tx, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            var ay = new DoubleAnimation(curY, ty, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            var aw = new DoubleAnimation(curW, tw, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            var ah = new DoubleAnimation(curH, th, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };

            Canvas.SetLeft(this, tx);
            Canvas.SetTop(this, ty);
            Width = tw;
            Height = th;
            Session.FloatingBounds = new Rect(tx, ty, tw, th);

            BeginAnimation(Canvas.LeftProperty, ax);
            BeginAnimation(Canvas.TopProperty, ay);
            BeginAnimation(WidthProperty, aw);
            BeginAnimation(HeightProperty, ah);
        }

        public void SyncMaximizedToCanvas()
        {
            if (!Session.IsMaximized || HostCanvas == null) return;
            double cw = Math.Max(MinWidth, HostCanvas.ActualWidth);
            double ch = Math.Max(MinHeight, HostCanvas.ActualHeight);
            ApplyBounds(new Rect(0, 0, cw, ch));
        }

        public void ToggleMaximize()
        {
            if (Session.IsMaximized)
            {
                Session.IsMaximized = false;
                IconMax.Icon = "win-max";
                if (_restoreBounds.Width > 50 && _restoreBounds.Height > 50)
                    AnimateBoundsTo(_restoreBounds, 230);
            }
            else
            {
                _restoreBounds = Session.FloatingBounds;
                Session.IsMaximized = true;
                IconMax.Icon = "win-restore";
                if (HostCanvas != null)
                    AnimateBoundsTo(new Rect(0, 0, Math.Max(MinWidth, HostCanvas.ActualWidth), Math.Max(MinHeight, HostCanvas.ActualHeight)), 230);
            }
        }

        private void OnTitleBarMouseDown(object sender, MouseButtonEventArgs e)
        {
            Activated?.Invoke(this);
            if (e.ClickCount == 2)
            {
                if (Keyboard.Modifiers == ModifierKeys.Control) BeginRename();
                else ToggleMaximize();
                e.Handled = true;
                return;
            }

            if (Session.IsMaximized)
            {
                var mouse = e.GetPosition(HostCanvas);
                Session.IsMaximized = false;
                IconMax.Icon = "win-max";
                double rw = _restoreBounds.Width > 200 ? _restoreBounds.Width : 760;
                double rh = _restoreBounds.Height > 200 ? _restoreBounds.Height : 520;
                ApplyBounds(new Rect(Math.Max(0, mouse.X - rw / 2), Math.Max(0, mouse.Y - 18), rw, rh));
            }

            _dragging = true;
            _dragStartInCanvas = e.GetPosition(HostCanvas);
            _originPos = new Point(Canvas.GetLeft(this), Canvas.GetTop(this));
            TitleBar.CaptureMouse();
            e.Handled = true;
        }

        private void OnTitleBarMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging || HostCanvas == null) return;
            var current = e.GetPosition(HostCanvas);
            double dx = current.X - _dragStartInCanvas.X;
            double dy = current.Y - _dragStartInCanvas.Y;

            double maxX = Math.Max(0, HostCanvas.ActualWidth - 90);
            double maxY = Math.Max(0, HostCanvas.ActualHeight - 44);
            double nx = Math.Max(0, Math.Min(maxX, _originPos.X + dx));
            double ny = Math.Max(0, Math.Min(maxY, _originPos.Y + dy));

            BeginAnimation(Canvas.LeftProperty, null);
            BeginAnimation(Canvas.TopProperty, null);
            Canvas.SetLeft(this, nx);
            Canvas.SetTop(this, ny);
            Session.FloatingBounds = new Rect(nx, ny, Width, Height);

            SnapPreviewChanged?.Invoke(this, DetectSnapZone(current));
        }

        private void OnTitleBarMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            TitleBar.ReleaseMouseCapture();
            var zone = DetectSnapZone(e.GetPosition(HostCanvas));
            SnapPreviewChanged?.Invoke(this, MdiSnapZone.None);
            if (zone != MdiSnapZone.None)
                SnapCommitted?.Invoke(this, zone);
        }

        private MdiSnapZone DetectSnapZone(Point pos)
        {
            if (HostCanvas == null || HostCanvas.ActualWidth < 420 || HostCanvas.ActualHeight < 300)
                return MdiSnapZone.None;

            const double edge = 22;
            bool nearLeft = pos.X <= edge;
            bool nearRight = pos.X >= HostCanvas.ActualWidth - edge;
            bool nearTop = pos.Y <= edge;
            bool nearBottom = pos.Y >= HostCanvas.ActualHeight - edge;

            if (nearLeft && nearTop) return MdiSnapZone.TopLeft;
            if (nearRight && nearTop) return MdiSnapZone.TopRight;
            if (nearLeft && nearBottom) return MdiSnapZone.BottomLeft;
            if (nearRight && nearBottom) return MdiSnapZone.BottomRight;
            if (nearLeft) return MdiSnapZone.LeftHalf;
            if (nearRight) return MdiSnapZone.RightHalf;
            if (nearTop) return MdiSnapZone.Maximize;
            return MdiSnapZone.None;
        }

        public void BeginRename()
        {
            EdtTitle.Text = Session.Title;
            TxtTitle.Visibility = Visibility.Collapsed;
            EdtTitle.Visibility = Visibility.Visible;
            EdtTitle.Focus();
            EdtTitle.SelectAll();
        }

        private void CommitRename()
        {
            if (!string.IsNullOrWhiteSpace(EdtTitle.Text))
                Session.Title = EdtTitle.Text.Trim();
            EdtTitle.Visibility = Visibility.Collapsed;
            TxtTitle.Visibility = Visibility.Visible;
        }

        private void OnRenameKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { CommitRename(); e.Handled = true; }
            else if (e.Key == Key.Escape)
            {
                EdtTitle.Visibility = Visibility.Collapsed;
                TxtTitle.Visibility = Visibility.Visible;
                e.Handled = true;
            }
        }

        private void OnRenameLostFocus(object sender, RoutedEventArgs e) => CommitRename();
        private void OnMinimizeClick(object sender, RoutedEventArgs e) => MinimizeRequested?.Invoke(this);
        private void OnMaximizeClick(object sender, RoutedEventArgs e) => ToggleMaximize();
        private void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this);

        private void ResizeBy(double dLeft, double dTop, double dWidth, double dHeight)
        {
            if (Session.IsMaximized) return;
            Activated?.Invoke(this);

            double x = Canvas.GetLeft(this);
            double y = Canvas.GetTop(this);
            double w = Width;
            double h = Height;

            double nw = Math.Max(MinWidth, w + dWidth);
            double nh = Math.Max(MinHeight, h + dHeight);

            if (dLeft != 0) x = Math.Max(0, x - (nw - w));
            if (dTop != 0) y = Math.Max(0, y - (nh - h));

            ApplyBounds(new Rect(x, y, nw, nh));
        }

        private void OnResizeLeft(object sender, DragDeltaEventArgs e) => ResizeBy(e.HorizontalChange, 0, -e.HorizontalChange, 0);
        private void OnResizeRight(object sender, DragDeltaEventArgs e) => ResizeBy(0, 0, e.HorizontalChange, 0);
        private void OnResizeTop(object sender, DragDeltaEventArgs e) => ResizeBy(0, e.VerticalChange, 0, -e.VerticalChange);
        private void OnResizeBottom(object sender, DragDeltaEventArgs e) => ResizeBy(0, 0, 0, e.VerticalChange);
        private void OnResizeTopLeft(object sender, DragDeltaEventArgs e) => ResizeBy(e.HorizontalChange, e.VerticalChange, -e.HorizontalChange, -e.VerticalChange);
        private void OnResizeTopRight(object sender, DragDeltaEventArgs e) => ResizeBy(0, e.VerticalChange, e.HorizontalChange, -e.VerticalChange);
        private void OnResizeBottomLeft(object sender, DragDeltaEventArgs e) => ResizeBy(e.HorizontalChange, 0, -e.HorizontalChange, e.VerticalChange);
        private void OnResizeBottomRight(object sender, DragDeltaEventArgs e) => ResizeBy(0, 0, e.HorizontalChange, e.VerticalChange);
    }
}
