using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace YTColorSubtitles
{
    /// <summary>
    /// The picture of the desktop, blurred, behind windows of glass. It moves against the window, so it looks like the window is see-through.
    /// The see-through windows of Windows 11 could do that too, but they need a setting that many people switch off, and turn gray when
    /// another window is in front.
    /// </summary>
    public static class Backdrop
    {
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out Box box);
        [StructLayout(LayoutKind.Sequential)]
        private struct Box { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo { public int Size; public Box Monitor, Work; public int Flags; }

        /// <summary>For the tests: another picture than the one of this PC.</summary>
        public static string OtherFile;
        private static string _made;
        private static BitmapSource _picture;
        /// <summary>How dark the darkest and how bright the brightest parts of the picture are, from 0 to 1.</summary>
        private static double _darkest, _brightest;

        /// <summary>Where Windows keeps the picture of the desktop, or null when it only has a color.</summary>
        private static string FileNow
        {
            get
            {
                if (OtherFile != null) return OtherFile;
                try
                {
                    string set = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string;
                    if (string.IsNullOrEmpty(set)) return null;
                    // Windows makes a copy of its own, which is there even when the file itself is gone or on another drive.
                    string copy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
                    return new[] { copy, set }.FirstOrDefault(File.Exists);
                }
                catch (System.Security.SecurityException) { return null; }
                catch (IOException) { return null; }
            }
        }

        /// <summary>The blurred picture, small, because nobody can see details in it. Null when there is none.</summary>
        private static BitmapSource Picture(double blur)
        {
            string file = FileNow;
            if (file == null) return null;
            string key = file + "|" + File.GetLastWriteTimeUtc(file).Ticks + "|" + blur;
            if (key == _made) return _picture;
            _made = key;
            _picture = null;
            try
            {
                BitmapImage raw = new BitmapImage();
                using (FileStream s = File.OpenRead(file))
                {
                    raw.BeginInit();
                    raw.CacheOption = BitmapCacheOption.OnLoad;
                    raw.DecodePixelWidth = 480;
                    raw.StreamSource = s;
                    raw.EndInit();
                }
                // The blur takes color from around the picture, so it is drawn a bit too big and the edges stay outside.
                int w = raw.PixelWidth, h = raw.PixelHeight;
                System.Windows.Controls.Image image = new System.Windows.Controls.Image { Source = raw, Stretch = Stretch.Fill, Width = w + 4 * blur, Height = h + 4 * blur, Effect = new BlurEffect { Radius = blur, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality } };
                image.Measure(new Size(image.Width, image.Height));
                image.Arrange(new Rect(0, 0, image.Width, image.Height));
                RenderTargetBitmap all = new RenderTargetBitmap((int)image.Width, (int)image.Height, 96, 96, PixelFormats.Pbgra32);
                all.Render(image);
                CroppedBitmap cut = new CroppedBitmap(all, new Int32Rect((int)(2 * blur), (int)(2 * blur), w, h));
                cut.Freeze();
                byte[] dots = new byte[w * h * 4];
                cut.CopyPixels(dots, w * 4, 0);
                double[] luma = Enumerable.Range(0, w * h / 7).Select(i => Util.Luma(Color.FromRgb(dots[i * 28 + 2], dots[i * 28 + 1], dots[i * 28]))).OrderBy(x => x).ToArray();
                _darkest = luma[(int)(luma.Length * 0.04)];
                _brightest = luma[(int)(luma.Length * 0.96)];
                _picture = cut;
            }
            // A picture in a kind that this PC can't open.
            catch (NotSupportedException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (COMException) { }
            return _picture;
        }

        /// <summary>The background for a window of the surface that is used now, or null for a plain one.</summary>
        public static Brush For(Window w)
        {
            Surface s = Surface.Now;
            if (!s.Clear) return null;
            BitmapSource picture = Picture(s.Blur);
            IntPtr h = new WindowInteropHelper(w).Handle;
            if (picture == null || h == IntPtr.Zero) return null;
            Box box;
            MonitorInfo m = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetWindowRect(h, out box) || !GetMonitorInfo(MonitorFromWindow(h, 2), ref m)) return null;
            double mw = m.Monitor.Right - m.Monitor.Left, mh = m.Monitor.Bottom - m.Monitor.Top, ww = box.Right - box.Left, wh = box.Bottom - box.Top;
            if (mw < 1 || mh < 1 || ww < 1 || wh < 1) return null;
            // The picture fills the screen, and what doesn't fit is cut off on both sides.
            double k = Math.Max(mw / picture.PixelWidth, mh / picture.PixelHeight), pw = picture.PixelWidth * k, ph = picture.PixelHeight * k;
            Rect part = new Rect((box.Left - m.Monitor.Left + (pw - mw) / 2) / pw, (box.Top - m.Monitor.Top + (ph - mh) / 2) / ph, ww / pw, wh / ph);
            // Outside of the screen the picture goes on, turned around, so there is never a hole.
            ImageBrush image = new ImageBrush(picture) { Viewbox = new Rect(0, 0, 1, 1), Viewport = new Rect(-part.X / part.Width, -part.Y / part.Height, 1 / part.Width, 1 / part.Height), TileMode = TileMode.FlipXY, Stretch = Stretch.Fill, Opacity = Clear(s) };
            DrawingGroup both = new DrawingGroup();
            RectangleGeometry unit = new RectangleGeometry(new Rect(0, 0, 1, 1));
            both.Children.Add(new GeometryDrawing(Ui.Brush(Look.Background), null, unit));
            both.Children.Add(new GeometryDrawing(image, null, unit));
            DrawingBrush brush = new DrawingBrush(both) { Stretch = Stretch.Fill };
            brush.Freeze();
            return brush;
        }

        /// <summary>As see-through as the surface wants, but text has to stay easy to read on the brightest part, or on the darkest one in a light theme.</summary>
        private static double Clear(Surface s)
        {
            const double Bright = 0.31, Dark = 0.78;
            double back = Util.Luma(Look.Background);
            if (Look.IsLight) return _darkest >= Dark ? s.SeeThrough : Math.Min(s.SeeThrough, Math.Max(0.12, (back - Dark) / Math.Max(0.01, back - _darkest)));
            return _brightest <= Bright ? s.SeeThrough : Math.Min(s.SeeThrough, Math.Max(0.12, (Bright - back) / Math.Max(0.01, _brightest - back)));
        }

        /// <summary>Keeps the background of a window in place while it moves.</summary>
        public static void Follow(Window w)
        {
            Action paint = () =>
            {
                Brush b = For(w);
                if (b != null) w.Background = b; else w.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Bg");
                MainWindow main = w as MainWindow;
                if (main != null) main.ShowThrough(b != null);
            };
            EventHandler moved = delegate { if (Surface.Now.Clear) paint(); };
            w.SourceInitialized += delegate { paint(); };
            w.LocationChanged += moved;
            w.SizeChanged += delegate { moved(null, null); };
            Look.Changed += paint;
            w.Closed += delegate { Look.Changed -= paint; };
        }
    }

    public partial class MainWindow
    {
        /// <summary>The big grid has the color of the theme, which would hide the picture behind it.</summary>
        internal void ShowThrough(bool on)
        {
            System.Windows.Controls.Grid g = (System.Windows.Controls.Grid)_root;
            if (g == null) return;
            if (on) g.Background = Brushes.Transparent; else g.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "Bg");
        }
    }
}
