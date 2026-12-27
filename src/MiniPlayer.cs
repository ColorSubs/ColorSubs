using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>
    /// A small video that stays on top of all windows. It shows the picture of the big one with its subtitles, so there is still only one player.
    /// </summary>
    public class MiniPlayer : Window
    {
        private readonly FrameworkElement _picture;
        private readonly Grid _tools = new Grid { Opacity = 0 };
        private readonly Button _play = Tool("\uE768", "Play or pause", 40);
        private bool _fitting;

        public event Action PlayPause, Back;
        public event Action<double> Skip;

        private static Button Tool(string icon, string name, double size)
        {
            Button b = new Button { Content = icon, Width = size, Height = size, Padding = new Thickness(0), FontSize = size * 0.42, Focusable = false, ToolTip = name, Margin = new Thickness(3), Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(150, 20, 20, 22)), BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)) };
            b.SetResourceReference(FontFamilyProperty, "Icons");
            AutomationProperties.SetName(b, name);
            return b;
        }

        /// <param name="picture">The part of the main window with the video and its subtitles.</param>
        public MiniPlayer(FrameworkElement picture)
        {
            _picture = picture;
            Title = "Mini player";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Background = Ui.Brush(Ui.Hex("#161618"));
            MinWidth = 200; MinHeight = 113;
            // Only an edge to pull on, and no bar with a title.
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0) });
            Grid root = new Grid();
            root.Children.Add(new Border { Background = new VisualBrush(picture) { Stretch = Stretch.Uniform }, Margin = new Thickness(0) });
            StackPanel middle = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Button back = Tool("\uE892", "Back 5 seconds", 30), forward = Tool("\uE893", "Forward 5 seconds", 30), home = Tool("\uE8A7", "Back to the editor", 28), close = Tool("\uE711", "Close", 28);
            middle.Children.Add(back);
            middle.Children.Add(_play);
            middle.Children.Add(forward);
            StackPanel corner = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(3) };
            corner.Children.Add(home);
            corner.Children.Add(close);
            _tools.Children.Add(middle);
            _tools.Children.Add(corner);
            root.Children.Add(_tools);
            Content = root;
            _play.Click += delegate { if (PlayPause != null) PlayPause(); };
            back.Click += delegate { if (Skip != null) Skip(-5000); };
            forward.Click += delegate { if (Skip != null) Skip(5000); };
            home.Click += delegate { if (Back != null) Back(); };
            close.Click += delegate { Close(); };
            MouseEnter += delegate { _tools.Opacity = 1; };
            MouseLeave += delegate { _tools.Opacity = 0; };
            MouseLeftButtonDown += (o, e) =>
            {
                if (e.ClickCount == 2) { if (Back != null) Back(); return; }
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            KeyDown += (o, e) => { if (e.Key == Key.Space && PlayPause != null) { PlayPause(); e.Handled = true; } else if (e.Key == Key.Escape) Close(); };
            SizeChanged += (o, e) => Fit(e);
        }

        public bool Playing { set { _play.Content = value ? "\uE769" : "\uE768"; } }

        private double Shape { get { return _picture.ActualHeight > 10 ? _picture.ActualWidth / _picture.ActualHeight : 16 / 9.0; } }

        /// <summary>Starts in the bottom right corner of the screen, or where it was the last time.</summary>
        public void Place()
        {
            string[] p = AppSettings.Get("mini", "").Split(' ');
            Rect screen = SystemParameters.WorkArea;
            Width = p.Length == 3 ? Math.Max(200, Math.Min(screen.Width, Util.ParseNum(p[2], 420))) : 420;
            Height = Width / Shape;
            double x = p.Length == 3 ? Util.ParseNum(p[0], -9999) : -9999, y = p.Length == 3 ? Util.ParseNum(p[1], -9999) : -9999;
            // A screen that isn't connected anymore.
            Rect all = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (!all.Contains(new Point(x + 60, y + 40))) { x = screen.Right - Width - 24; y = screen.Bottom - Height - 24; }
            // The tests work outside of the screen.
            Window main = Application.Current == null ? null : Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
            Left = main != null && main.Left < -3000 ? main.Left : x;
            Top = y;
            Closing += delegate { AppSettings.Set("mini", Util.Num(Math.Round(Left)) + " " + Util.Num(Math.Round(Top)) + " " + Util.Num(Math.Round(ActualWidth))); };
        }

        /// <summary>Keeps the shape of the video, so there are no black bars.</summary>
        private void Fit(SizeChangedEventArgs e)
        {
            if (_fitting || !IsLoaded) return;
            _fitting = true;
            double shape = Shape;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                if (e.WidthChanged) Height = ActualWidth / shape; else Width = ActualHeight * shape;
                _fitting = false;
            }));
        }
    }

    public partial class MainWindow
    {
        private MiniPlayer _mini;

        private void WireMini()
        {
            Get<Button>("MiniBtn").Click += delegate { ToggleMini(); };
            Closed += delegate { if (_mini != null) _mini.Close(); };
        }

        private void ToggleMini()
        {
            if (_mini != null) { _mini.Close(); return; }
            if (_tube != null) { Status("The mini player is for video files. YouTube's player can only be shown where it is."); return; }
            _mini = new MiniPlayer(Stage) { Playing = _playing };
            _mini.PlayPause += PlayPause;
            _mini.Skip += ms => Seek(_pos + ms);
            _mini.Back += delegate { _mini.Close(); ComeForward(); };
            _mini.Closed += delegate { _mini = null; };
            _mini.Place();
            _mini.Show();
        }
    }
}
