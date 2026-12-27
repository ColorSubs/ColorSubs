using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace YTColorSubtitles
{
    /// <summary>Links to videos on YouTube. This has nothing of the browser in it, so it works without that.</summary>
    public static class TubeLink
    {
        private static readonly Regex Video = new Regex(@"^(?:https?://)?(?:www\.|m\.|music\.)?(?:youtube(?:-nocookie)?\.com/(?:watch\?(?:[^#\s]*&)?v=|shorts/|live/|embed/)|youtu\.be/)(?<id>[\w-]{11})(?![\w-])(?<rest>\S*)$", RegexOptions.IgnoreCase);

        /// <summary>The name of the video in a link, 11 letters, or null when it is no link to one video.</summary>
        public static string IdOf(string link)
        {
            Match m = Video.Match((link ?? "").Trim());
            return m.Success ? m.Groups["id"].Value : null;
        }

        /// <summary>Where a link wants to start, in ms, for example with t=90s or t=1m30s.</summary>
        public static double StartOf(string link)
        {
            Match m = Regex.Match(link ?? "", @"[?&#](?:t|start)=(?:(\d{1,3})h)?(?:(\d{1,4})m)?(?:(\d{1,6})s?)?");
            if (!m.Success) return 0;
            Func<int, double> n = g => Util.ParseNum(m.Groups[g].Value, 0);
            return ((n(1) * 60 + n(2)) * 60 + n(3)) * 1000;
        }

        public static string Short(string id) { return "https://youtu.be/" + id; }
    }

    /// <summary>
    /// YouTube's own player in the app. Nothing is downloaded, and nothing is shown in front of it, because YouTube doesn't allow that:
    /// the subtitles have a screen of their own next to it.
    /// </summary>
    public class TubePlayer
    {
        private const string Host = "ytcolorsubtitles.example";
        public static string Folder = Path.Combine(SpeechTools.Root, "webview");
        private readonly WebView2 _web = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(22, 22, 24) };
        private readonly string _id;
        private readonly double _start;
        private readonly Stopwatch _since = new Stopwatch();
        private double _time, _rate = 1;
        private bool _gone;
        // What the app asked for a moment ago. The messages that are still on their way say something older.
        private readonly Stopwatch _asked = new Stopwatch(), _sought = new Stopwatch();
        private bool _want;
        private double _target;

        /// <summary>The length of the video in ms and its title.</summary>
        public event Action<double, string> Ready;
        /// <summary>True when it starts to play, false when it stops, also when somebody clicks in the player itself.</summary>
        public event Action<bool> Changed;
        /// <summary>The place in ms, when it isn't playing and somebody moved it in the player.</summary>
        public event Action<double> Moved;
        public event Action<string> Failed;

        public FrameworkElement View { get { return _web; } }

        /// <summary>The player gets room for at least 480 x 270 points, as YouTube wants it. On a small screen it is shown smaller.</summary>
        public void Fit(double width) { if (width > 1) _web.ZoomFactor = Math.Min(1, width / 480); }
        public bool IsPlaying { get; private set; }

        /// <summary>The place in the video, in ms. Between two messages of the player the clock goes on.</summary>
        public double Now { get { return _time + (IsPlaying ? Math.Min(1500, _since.Elapsed.TotalMilliseconds * _rate) : 0); } }

        public TubePlayer(string id, double start)
        {
            _id = id;
            _start = start;
        }

        /// <summary>Puts the one part that has to be a file of its own on the disk. The rest is inside this program.</summary>
        private static void Unpack()
        {
            string page = Path.Combine(Folder, "page"), loader = Path.Combine(Folder, "WebView2Loader.dll");
            Directory.CreateDirectory(page);
            using (Stream s = typeof(TubePlayer).Assembly.GetManifestResourceStream("WebView2Loader.dll"))
            {
                byte[] data = new byte[s.Length];
                int at = 0, n;
                while ((n = s.Read(data, at, data.Length - at)) > 0) at += n;
                if (!File.Exists(loader) || !File.ReadAllBytes(loader).SequenceEqual(data)) File.WriteAllBytes(loader, data);
            }
            using (Stream s = typeof(TubePlayer).Assembly.GetManifestResourceStream("player.html"))
            using (StreamReader r = new StreamReader(s)) File.WriteAllText(Path.Combine(page, "player.html"), r.ReadToEnd(), new UTF8Encoding(false));
        }

        private static bool _loader;

        /// <summary>Starts the player. It takes a moment, and then Ready or Failed comes.</summary>
        public async void Start()
        {
            try
            {
                if (!Environment.Is64BitProcess) throw new NotSupportedException("It needs a 64-bit Windows.");
                Unpack();
                if (!_loader) CoreWebView2Environment.SetLoaderDllFolderPath(Folder);
                _loader = true;
                CoreWebView2Environment made = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Folder, "data"),
                    // It only plays when somebody presses play in the app, but the page can't know that.
                    new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
                if (_gone) return;
                await _web.EnsureCoreWebView2Async(made);
                if (_gone) return;
                CoreWebView2 core = _web.CoreWebView2;
                core.SetVirtualHostNameToFolderMapping(Host, Path.Combine(Folder, "page"), CoreWebView2HostResourceAccessKind.DenyCors);
                core.Settings.AreDevToolsEnabled = core.Settings.AreDefaultContextMenusEnabled = core.Settings.IsStatusBarEnabled = core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsZoomControlEnabled = core.Settings.IsPasswordAutosaveEnabled = core.Settings.IsGeneralAutofillEnabled = false;
                // Only our own page is shown here. "Watch on YouTube" opens in the real browser.
                core.NavigationStarting += (o, e) => { if (!e.Uri.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true; };
                core.NewWindowRequested += (o, e) =>
                {
                    e.Handled = true;
                    if (Regex.IsMatch(e.Uri, @"^https://([\w-]+\.)*(youtube\.com|youtu\.be|google\.com)/", RegexOptions.IgnoreCase)) Process.Start(e.Uri);
                };
                core.DownloadStarting += (o, e) => { e.Cancel = true; };
                core.PermissionRequested += (o, e) => { e.State = CoreWebView2PermissionState.Deny; };
                core.WebMessageReceived += (o, e) => { if (e.Source.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase)) Hear(e.TryGetWebMessageAsString()); };
                core.ProcessFailed += delegate { Fail("The player stopped. Load the link again."); };
                Fit(_web.ActualWidth);
                core.Navigate("https://" + Host + "/player.html#" + _id + "," + ((int)(_start / 1000)).ToString(Util.Inv));
            }
            catch (WebView2RuntimeNotFoundException) { Fail("This PC doesn't have the web part of Windows that YouTube's player needs (Microsoft Edge WebView2 Runtime). You can get it from Microsoft for free."); }
            catch (Exception ex) { Log.Write("The YouTube player", ex); Fail("The player couldn't be started. " + ex.Message); }
        }

        private void Fail(string why) { if (!_gone && Failed != null) Failed(why); }

        /// <summary>What the page says, like {"time": 12.3, "state": 1}. It comes from a web page, so only numbers and a title are taken.</summary>
        private void Hear(string text)
        {
            if (_gone || text == null || text.Length > 4000) return;
            Dictionary<string, object> m;
            try { m = new JavaScriptSerializer().DeserializeObject(text) as Dictionary<string, object>; }
            catch (ArgumentException) { return; }
            if (m == null) return;
            Func<string, double> number = k => { object v; double d; return m.TryGetValue(k, out v) && v != null && double.TryParse(Convert.ToString(v, Util.Inv), System.Globalization.NumberStyles.Float, Util.Inv, out d) && !double.IsNaN(d) && !double.IsInfinity(d) ? d : -1; };
            double error = number("error"), length = number("length"), time = number("time"), state = number("state"), rate = number("rate");
            if (error >= 0)
            {
                Fail(error == 101 || error == 150 ? "The owner of this video doesn't allow it to be played in other apps." : error == 100 ? "This video isn't there anymore, or it is private." : error == 5 ? "This video can't be played here." : error == 0 ? "YouTube can't be reached. Check your internet connection." : "YouTube says that this video can't be played (" + error + ").");
                return;
            }
            if (rate > 0) _rate = rate;
            bool play = state == 1, late = _asked.IsRunning && _asked.ElapsedMilliseconds < 900 && play != _want;
            if (time >= 0 && _sought.IsRunning && _sought.ElapsedMilliseconds < 1200 && Math.Abs(time * 1000 - _target) > 1500) time = -1;
            if (time >= 0)
            {
                double ms = time * 1000;
                if (!play && Math.Abs(ms - _time) > 200 && Moved != null && !IsPlaying) { _time = ms; Moved(ms); }
                _time = ms;
                _since.Restart();
            }
            // 3 is waiting for more of the video. The time stands still then.
            if (state >= 0 && !late && play != IsPlaying && state != 3) { IsPlaying = play; if (Changed != null) Changed(play); }
            object title;
            if (m.ContainsKey("ready") && Ready != null) Ready(Math.Max(0, length) * 1000, m.TryGetValue("title", out title) ? title as string ?? "" : "");
        }

        private void Tell(string script)
        {
            if (_gone || _web.CoreWebView2 == null) return;
            _web.CoreWebView2.ExecuteScriptAsync(script);
        }

        public void Play() { Ask(true); Tell("go('play')"); }
        public void Pause() { _time = Now; IsPlaying = false; Ask(false); Tell("go('pause')"); }
        private void Ask(bool play) { _want = play; _asked.Restart(); }

        public void Seek(double ms)
        {
            _time = _target = ms;
            _since.Restart();
            _sought.Restart();
            Ask(IsPlaying || (_want && _asked.IsRunning && _asked.ElapsedMilliseconds < 900));
            Tell("go('seek'," + (ms / 1000).ToString("0.###", Util.Inv) + ")");
        }

        public void Close()
        {
            _gone = true;
            IsPlaying = false;
            _web.Dispose();
        }
    }

    /// <summary>Asks for a link.</summary>
    public class LinkWindow : DarkWindow
    {
        private readonly TextBox _box = new TextBox { Margin = new Thickness(0, 12, 0, 0), FontSize = 14 };
        public string Link { get; private set; }

        public LinkWindow(string first)
        {
            Title = "Play a YouTube link";
            Width = 470; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            StackPanel p = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
            p.Children.Add(new TextBlock { Text = "Paste the link of a video. It plays in YouTube's own player, and your subtitles run right next to it.", TextWrapping = TextWrapping.Wrap, LineHeight = 20 });
            _box.Text = first ?? "";
            AutomationProperties.SetName(_box, "Link");
            p.Children.Add(_box);
            TextBlock why = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 8, 0, 0) };
            why.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            Hyperlink terms = new Hyperlink(new Run("YouTube's terms")) { ToolTip = "https://www.youtube.com/t/terms" };
            terms.SetResourceReference(TextElement.ForegroundProperty, "Accent");
            terms.Click += delegate { Process.Start("https://www.youtube.com/t/terms"); };
            const string Normal = "Nothing is downloaded, so Speech to text and the sound waves still need the video file. ";
            Action<string> say = s => { why.Inlines.Clear(); why.Inlines.Add(new Run(s)); if (s == Normal) { why.Inlines.Add(terms); why.Inlines.Add(new Run(" apply.")); } };
            say(Normal);
            p.Children.Add(why);
            Button ok = new Button { Content = "Play", MinWidth = 90, IsDefault = true }, close = new Button { Content = "Cancel", MinWidth = 84, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
            ok.SetResourceReference(StyleProperty, "Primary");
            ok.Click += delegate
            {
                if (TubeLink.IdOf(_box.Text) == null) { say(_box.Text.Trim().Length == 0 ? "Paste a link first." : "This isn't the link of a YouTube video. It should look like https://youtu.be/ and then 11 letters."); _box.Focus(); return; }
                Link = _box.Text.Trim();
                try { DialogResult = true; }
                catch (InvalidOperationException) { Close(); }
            };
            close.Click += delegate { Close(); };
            _box.TextChanged += delegate { say(Normal); };
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            row.Children.Add(ok);
            row.Children.Add(close);
            p.Children.Add(row);
            Content = p;
            Loaded += delegate { _box.Focus(); _box.SelectAll(); };
        }
    }

    public partial class MainWindow
    {
        private TubePlayer _tube;
        /// <summary>The link of the video that plays from YouTube, or null.</summary>
        private string _link;
        private Border _tubeFrame;

        private void WireLinks()
        {
            Get<Button>("LinkBtn").Click += delegate { AskLink(null); };
            // The word only fits when the video area is wide enough.
            Get<FrameworkElement>("VideoCard").SizeChanged += delegate(object o, SizeChangedEventArgs e) { Get<TextBlock>("LinkText").Visibility = e.NewSize.Width >= 620 ? Visibility.Visible : Visibility.Collapsed; };
            Get<Button>("LinkBtn2").Click += delegate { AskLink(null); };
        }

        /// <summary>Ctrl+V outside of the text boxes: a link to a video is asked about. Returns false when something else was copied.</summary>
        private bool PasteLink()
        {
            try { return PasteLink(Clipboard.ContainsText() ? Clipboard.GetText().Trim() : ""); }
            catch (System.Runtime.InteropServices.COMException) { return false; }
        }

        private bool PasteLink(string text)
        {
            if (TubeLink.IdOf(text) == null) return false;
            AskLink(text);
            return true;
        }

        private void AskLink(string first)
        {
            if (first == null)
            {
                // Somebody who just copied a link wants that one.
                try { first = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : ""; }
                catch (System.Runtime.InteropServices.COMException) { first = ""; }
                if (TubeLink.IdOf(first) == null) first = "";
            }
            LinkWindow w = new LinkWindow(first) { Owner = this };
            if (w.ShowDialog() == true) LoadLink(w.Link);
        }

        /// <summary>Plays a video from YouTube next to the subtitles.</summary>
        public void LoadLink(string link)
        {
            string id = TubeLink.IdOf(link);
            if (id == null) return;
            Pause();
            CloseVideo();
            StopCopy();
            StopSound();
            _mediaPath = null;
            Get<ComboBox>("TrackBox").Visibility = Visibility.Collapsed;
            _link = TubeLink.Short(id);
            double start = TubeLink.StartOf(link);
            if (start > 0) _pos = start;
            RememberVideo();
            TubePlayer tube = _tube = new TubePlayer(id, _pos);
            _tubeFrame = new Border { Child = tube.View, Background = Brushes.Black };
            Get<Grid>("VideoArea").Children.Insert(0, _tubeFrame);
            NoVideo.Visibility = Visibility.Collapsed;
            FitStage();
            Status("Opening the video on YouTube");
            tube.Ready += (length, title) =>
            {
                if (_tube != tube) return;
                _videoLength = length;
                Badges.Best("links", 1);
                if (_path == null && _suggestedName == null && title.Length > 0) _suggestedName = ManyLanguages.SafeName(title);
                Refresh();
                Resume();
                Status("The video plays from YouTube. Your subtitles run next to it, because nothing may cover YouTube's player.");
            };
            tube.Changed += play =>
            {
                if (_tube != tube) return;
                // Somebody clicked in the player itself.
                if (play && !_playing) { _pos = tube.Now; Follow(-1); }
                else if (!play && _playing) { _pos = tube.Now; Pause(); ShowTime(_pos); }
            };
            tube.Moved += ms => { if (_tube == tube && !_playing) { _pos = Math.Min(Timeline.Length, ms); ShowTime(_pos); } };
            tube.Failed += why =>
            {
                if (_tube != tube) return;
                CloseVideo();
                Dialog.Show(this, "This link can't be played", why, "OK");
            };
            tube.Start();
        }

        private void CloseLink()
        {
            if (_tubeFrame != null) Get<Grid>("VideoArea").Children.Remove(_tubeFrame);
            if (_tube != null) _tube.Close();
            _tube = null;
            _tubeFrame = null;
            _link = null;
        }

        /// <summary>Two screens in one area: beside each other or on top of each other, whatever makes them bigger.</summary>
        private void FitLink(double w, double h)
        {
            const double Gap = 8, Shape = 16 / 9.0;
            Func<double, double, double> wide = (a, b) => Math.Max(0, Math.Min(a, b * Shape));
            double beside = wide((w - Gap) / 2, h), above = wide(w, (h - Gap) / 2);
            bool side = beside >= above;
            double x = Math.Floor(Math.Max(beside, above)), y = Math.Floor(x / Shape);
            if (_tube != null) _tube.Fit(x);
            foreach (FrameworkElement e in new FrameworkElement[] { _tubeFrame, Stage })
            {
                e.Width = x;
                e.Height = y;
                e.HorizontalAlignment = HorizontalAlignment.Left;
                e.VerticalAlignment = VerticalAlignment.Top;
                bool second = e == Stage;
                e.Margin = side ? new Thickness((w - 2 * x - Gap) / 2 + (second ? x + Gap : 0), (h - y) / 2, 0, 0) : new Thickness((w - x) / 2, (h - 2 * y - Gap) / 2 + (second ? y + Gap : 0), 0, 0);
            }
        }
    }
}
