using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>
    /// The whole video in one small strip under the timeline, with every subtitle in its color. The bright window is the part the
    /// timeline shows: drag it to scroll, or drag one of its ends to zoom.
    /// </summary>
    public class OverviewView : FrameworkElement
    {
        public const double Size = 18;
        private readonly TimelineView _line;
        private readonly DrawingVisual _view = new DrawingVisual(), _head = new DrawingVisual();
        private DrawingGroup _marks;
        private int _drag;
        private double _grab, _start, _length;

        public OverviewView() : this(null) { }

        public OverviewView(TimelineView line)
        {
            _line = line;
            ClipToBounds = true;
            Height = Size;
            ToolTip = "The whole video. Drag the bright part to scroll, and its ends to zoom. Double-click to see everything.";
            AddVisualChild(_view);
            AddVisualChild(_head);
            if (line == null) return;
            line.ViewChanged += DrawView;
            line.PositionChanged += PlaceHead;
        }

        protected override int VisualChildrenCount { get { return 2; } }
        protected override Visual GetVisualChild(int index) { return index == 0 ? _view : _head; }
        protected override HitTestResult HitTestCore(PointHitTestParameters p) { return new PointHitTestResult(this, p.HitPoint); }

        private double Total { get { return Math.Max(1000, Math.Max(_line.Length, _line.ViewStart + _line.ViewLength)); } }
        private double X(double ms) { return ms / Total * ActualWidth; }

        /// <summary>For new subtitles, other times or a new video.</summary>
        public void Refresh()
        {
            _marks = null;
            InvalidateVisual();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            Refresh();
        }

        private void DrawMarks()
        {
            _marks = new DrawingGroup();
            double w = ActualWidth, h = ActualHeight;
            using (DrawingContext dc = _marks.Open())
            {
                dc.DrawRectangle(Ui.Brush(Ui.Mix(Ui.Field, Ui.Bg, 0.5)), null, new Rect(0, 0, w, h));
                if (_line.Sound != null)
                    for (int x = 0; x < w; x += 2)
                    {
                        double peak, loud;
                        _line.Sound.Read(x / w * Total, (x + 2) / w * Total, out peak, out loud);
                        double high = Math.Max(0.5, loud * (h / 2 - 1));
                        dc.DrawRectangle(Ui.Brush(Ui.Mix(Ui.Field, Ui.Text, 0.22)), null, new Rect(x, h / 2 - high, 1.4, high * 2));
                    }
                if (_line.Doc != null)
                    foreach (SubLine l in _line.Doc.Lines.Where(x => !x.IsComment))
                        dc.DrawRectangle(Ui.Brush(Ui.Mix(Ui.Field, TimelineView.Visible(l), 0.75)), null, new Rect(X(l.Start), h / 2 - 2.5, Math.Max(1, X(l.End) - X(l.Start) - 0.5), 5));
            }
            _marks.Freeze();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_line == null || ActualWidth < 10) return;
            if (_marks == null) DrawMarks();
            dc.DrawDrawing(_marks);
            DrawView();
            PlaceHead();
        }

        private void DrawView()
        {
            if (_line == null || ActualWidth < 10) return;
            // A longer total moves every mark.
            using (DrawingContext dc = _view.RenderOpen())
            {
                Rect r = ViewRect;
                Color c = Look.IsLight ? Colors.Black : Colors.White;
                dc.DrawRoundedRectangle(Ui.Brush(Color.FromArgb(_drag > 0 ? (byte)52 : (byte)34, c.R, c.G, c.B)), new Pen(Ui.Brush(Ui.Mix(Ui.Field, Look.Accent, 0.85)), 1.3), r, 4, 4);
                if (r.Width > 16)
                    foreach (double x in new[] { r.Left + 3.5, r.Right - 3.5 })
                        dc.DrawRoundedRectangle(Ui.Brush(Ui.Mix(Ui.Field, c, 0.7)), null, new Rect(x - 1, r.Top + 4, 2, r.Height - 8), 1, 1);
            }
        }

        private Rect ViewRect
        {
            get
            {
                double a = X(_line.ViewStart), b = Math.Min(ActualWidth, X(_line.ViewStart + _line.ViewLength));
                // Far zoomed in it would be too small to grab.
                if (b - a < 14) { double m = Math.Max(7, Math.Min(ActualWidth - 7, (a + b) / 2)); a = m - 7; b = m + 7; }
                return new Rect(a + 0.7, 0.7, Math.Max(1, b - a - 1.4), ActualHeight - 1.4);
            }
        }

        private void PlaceHead()
        {
            using (DrawingContext dc = _head.RenderOpen())
                dc.DrawRectangle(Ui.Brush(Ui.Accent), null, new Rect(X(_line.Position) - 0.8, 0, 1.6, ActualHeight));
        }

        private int PartAt(double x)
        {
            Rect r = ViewRect;
            if (x < r.Left - 4 || x > r.Right + 4) return 0;
            if (r.Width < 20) return 3;
            return x < r.Left + 7 ? 1 : x > r.Right - 7 ? 2 : 3;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (_line == null) return;
            e.Handled = true;
            if (e.ClickCount == 2) { _line.ShowAll(); return; }
            Press(e.GetPosition(this).X);
            CaptureMouse();
        }

        public void Press(double x)
        {
            _drag = PartAt(x);
            // A click next to the window brings it there.
            if (_drag == 0) { _line.SetView(x / ActualWidth * Total - _line.ViewLength / 2, _line.ViewLength); _drag = 3; }
            _grab = x; _start = _line.ViewStart; _length = _line.ViewLength;
            DrawView();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_line != null) MoveTo(e.GetPosition(this).X);
        }

        public void MoveTo(double x)
        {
            if (_drag == 0) { int part = PartAt(x); Cursor = part == 0 ? Cursors.Hand : part == 3 ? Cursors.ScrollWE : Cursors.SizeWE; return; }
            Drag((x - _grab) / ActualWidth * Total);
        }

        /// <summary>Moves the window or one of its ends by this many ms from where it was grabbed.</summary>
        private void Drag(double ms)
        {
            if (_drag == 3) _line.SetView(_start + ms, _length);
            else if (_drag == 1) { double end = _start + _length, a = Math.Max(0, Math.Min(end - 500, _start + ms)); _line.SetView(a, end - a); }
            else if (_drag == 2) _line.SetView(_start, Math.Max(500, _length + ms));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }
        protected override void OnLostMouseCapture(MouseEventArgs e) { Release(); }
        public void Release() { _drag = 0; if (_line != null) DrawView(); }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (_line != null) _line.SetView(_line.ViewStart - e.Delta / 120.0 * _line.ViewLength * 0.2, _line.ViewLength);
            e.Handled = true;
        }
    }
}
