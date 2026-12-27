using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace YTColorSubtitles
{
    /// <summary>A picture of the app for a report. Only the windows of the app are in it, never the desktop or another program.</summary>
    public static class AppPicture
    {
        /// <summary>Wider pictures only make the report slow, and nobody can read more in them.</summary>
        private const int Widest = 2560;

        /// <summary>Puts something into the clipboard. The tests put something else here, so the clipboard of the user stays the way it is.</summary>
        public static Action<object> ToClipboard = o => Clipboard.SetDataObject(o, true);

        /// <summary>Takes the picture, or returns null when no window is open.</summary>
        /// <param name="without">Windows that are not part of what went wrong, like the one for the report.</param>
        public static BitmapSource Take(params Window[] without)
        {
            List<Window> all = Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible && w.WindowState != WindowState.Minimized && !without.Contains(w) && w.Content is FrameworkElement && ((FrameworkElement)w.Content).ActualWidth > 1).ToList();
            Window main = all.OfType<MainWindow>().FirstOrDefault() ?? all.FirstOrDefault();
            if (main == null) return null;
            // The big window first, and what lies on top of it after that. A window somewhere else would only make the picture huge.
            Rect whole = Place(main);
            List<Window> shown = new[] { main }.Concat(all.Where(w => w != main && Place(w).IntersectsWith(whole))).ToList();
            foreach (Window w in shown) whole.Union(Place(w));
            double k = Math.Min(1, Widest / whole.Width);
            DrawingVisual v = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
            using (DrawingContext d = v.RenderOpen())
            {
                d.DrawRectangle(Ui.Brush(Ui.Bg), null, new Rect(0, 0, whole.Width * k, whole.Height * k));
                foreach (Window w in shown)
                {
                    FrameworkElement e = (FrameworkElement)w.Content;
                    Rect at = Place(w);
                    Vector off = VisualTreeHelper.GetOffset(e);
                    Rect to = new Rect((at.X - whole.X) * k, (at.Y - whole.Y) * k, at.Width * k, at.Height * k);
                    d.DrawRectangle(w.Background ?? Ui.Brush(Ui.Bg), w == main ? null : new Pen(Ui.Brush(Ui.Dim), 1), to);
                    d.DrawRectangle(new VisualBrush(e) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(off.X, off.Y, e.ActualWidth, e.ActualHeight), Stretch = Stretch.Fill }, null, to);
                }
            }
            return Flat(v, whole.Width * k, whole.Height * k);
        }

        /// <summary>Where the inside of a window is on the screen, in real pixels.</summary>
        private static Rect Place(Window w)
        {
            FrameworkElement e = (FrameworkElement)w.Content;
            return new Rect(e.PointToScreen(new Point()), e.PointToScreen(new Point(e.ActualWidth, e.ActualHeight)));
        }

        internal static BitmapSource Flat(Visual v, double wide, double high)
        {
            RenderTargetBitmap b = new RenderTargetBitmap(Math.Max(2, (int)Math.Round(wide)), Math.Max(2, (int)Math.Round(high)), 96, 96, PixelFormats.Pbgra32);
            b.Render(v);
            return Solid(b);
        }

        /// <summary>The same picture without see-through parts. Some programs show those in black, and Windows itself sometimes says that all of it is see-through.</summary>
        public static BitmapSource Solid(BitmapSource b)
        {
            FormatConvertedBitmap f = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0);
            int row = f.PixelWidth * 4;
            byte[] all = new byte[row * f.PixelHeight];
            f.CopyPixels(all, row, 0);
            BitmapSource s = BitmapSource.Create(f.PixelWidth, f.PixelHeight, 96, 96, PixelFormats.Bgr32, null, all, row);
            s.Freeze();
            return s;
        }

        public static byte[] Png(BitmapSource b)
        {
            PngBitmapEncoder e = new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(b));
            using (MemoryStream m = new MemoryStream()) { e.Save(m); return m.ToArray(); }
        }

        /// <summary>Returns false when another program holds the clipboard.</summary>
        public static bool Copy(object what)
        {
            BitmapSource b = what as BitmapSource;
            DataObject o = new DataObject();
            if (b == null) o.SetText((string)what);
            else { o.SetImage(b); o.SetData("PNG", new MemoryStream(Png(b)), false); }
            try { ToClipboard(o); return true; }
            catch (ExternalException) { return false; }
        }

        /// <summary>A picture from the clipboard, for example from Windows + Shift + S. Null when there is none.</summary>
        public static BitmapSource Pasted()
        {
            try { return Clipboard.ContainsImage() && !Clipboard.ContainsText() ? Solid(Clipboard.GetImage()) : null; }
            catch (ExternalException) { return null; }
        }
    }

    /// <summary>Shows the picture big. Dragging over something covers it, for good.</summary>
    public class CoverWindow : DarkWindow
    {
        private readonly BitmapSource _from;
        private readonly Canvas _top = new Canvas { Background = Brushes.Transparent, Cursor = Cursors.Cross, ClipToBounds = true };
        private readonly Button _undo = new Button { Content = "Undo", MinWidth = 84, IsEnabled = false };
        private readonly double _k;
        private Point? _start;
        private Rectangle _now;

        /// <summary>The picture with everything covered, or null when nothing should change.</summary>
        public BitmapSource Result { get; private set; }

        public CoverWindow(BitmapSource picture)
        {
            _from = picture;
            Title = "Hide something";
            SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Rect room = SystemParameters.WorkArea;
            _k = Math.Min(1, Math.Min(Math.Min(1100, room.Width - 100) / picture.PixelWidth, Math.Min(680, room.Height - 210) / picture.PixelHeight));
            StackPanel p = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
            p.Children.Add(new TextBlock { Text = "Drag over everything that nobody should see.", Margin = new Thickness(0, 0, 0, 10) });
            Grid g = new Grid { Width = picture.PixelWidth * _k, Height = picture.PixelHeight * _k, HorizontalAlignment = HorizontalAlignment.Center };
            Image i = new Image { Source = picture, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(_top, "The picture");
            g.Children.Add(i);
            g.Children.Add(_top);
            p.Children.Add(g);
            DockPanel bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false, MinWidth = 320 };
            Button ok = new Button { Content = "Done", MinWidth = 96, IsDefault = true }, no = new Button { Content = "Cancel", MinWidth = 84, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
            ok.SetResourceReference(StyleProperty, "Primary");
            DockPanel.SetDock(no, Dock.Right);
            DockPanel.SetDock(ok, Dock.Right);
            DockPanel.SetDock(_undo, Dock.Left);
            foreach (Button b in new[] { _undo, no, ok }) bottom.Children.Add(b);
            p.Children.Add(bottom);
            Content = p;
            _top.MouseLeftButtonDown += (o, e) => { _top.CaptureMouse(); Begin(e.GetPosition(_top)); };
            _top.MouseMove += (o, e) => { if (_start != null) To(e.GetPosition(_top)); };
            _top.MouseLeftButtonUp += (o, e) => { _top.ReleaseMouseCapture(); End(); };
            _undo.Click += delegate { if (_top.Children.Count > 0) _top.Children.RemoveAt(_top.Children.Count - 1); _undo.IsEnabled = _top.Children.Count > 0; };
            ok.Click += delegate { Result = Covered(); Close(); };
            no.Click += delegate { Close(); };
        }

        internal void Begin(Point at)
        {
            _start = at;
            _now = new Rectangle { Fill = Brushes.Black, Stroke = Brushes.White, StrokeThickness = 1 };
            _top.Children.Add(_now);
            To(at);
        }

        internal void To(Point at)
        {
            Rect r = new Rect(_start.Value, new Point(Math.Max(0, Math.Min(_from.PixelWidth * _k, at.X)), Math.Max(0, Math.Min(_from.PixelHeight * _k, at.Y))));
            Canvas.SetLeft(_now, r.X);
            Canvas.SetTop(_now, r.Y);
            _now.Width = r.Width;
            _now.Height = r.Height;
        }

        internal void End()
        {
            if (_start == null) return;
            // A click alone covers nothing.
            if (_now.Width < 4 || _now.Height < 4) _top.Children.Remove(_now);
            _start = null;
            _undo.IsEnabled = _top.Children.Count > 0;
        }

        /// <summary>Black and not blurred, because blurred words can sometimes be read again.</summary>
        private BitmapSource Covered()
        {
            if (_top.Children.Count == 0) return null;
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext d = v.RenderOpen())
            {
                d.DrawImage(_from, new Rect(0, 0, _from.PixelWidth, _from.PixelHeight));
                foreach (Rectangle r in _top.Children) d.DrawRectangle(Brushes.Black, null, new Rect(Canvas.GetLeft(r) / _k, Canvas.GetTop(r) / _k, r.Width / _k, r.Height / _k));
            }
            return AppPicture.Flat(v, _from.PixelWidth, _from.PixelHeight);
        }
    }
}
