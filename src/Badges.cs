using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace YTColorSubtitles
{
    /// <summary>A little prize for something you did.</summary>
    public class Badge
    {
        public string Id, Icon, Name, What, Counter;
        public int Goal = 1;
        public Color Color;
        /// <summary>Only its name is shown until somebody finds it.</summary>
        public bool Secret;

        public int Count { get { return Math.Min(Goal, Badges.Count(Counter)); } }
        public bool Earned { get { return Badges.When(Id) != null; } }
    }

    /// <summary>Counts what was done and remembers which badges were earned. Everything stays in one small file on this PC.</summary>
    public static class Badges
    {
        // Not a constant, so the tests don't touch the real ones.
        public static string FileName = Path.Combine(SpeechTools.Root, "badges.txt");
        private static Dictionary<string, string> _all;
        private static string _from;

        /// <summary>Badges that were just earned.</summary>
        public static event Action<List<Badge>> Got;

        private static Badge New(string id, string icon, uint color, string name, string what, string counter, int goal = 1, bool secret = false)
        {
            return new Badge { Id = id, Icon = icon, Color = Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color), Name = name, What = what, Counter = counter, Goal = goal, Secret = secret };
        }

        public static readonly Badge[] List =
        {
            New("first", "\uE70F", 0x5CC8FF, "First steps", "Save your first subtitle file", "files"),
            New("100", "\uE8A4", 0x4CD964, "Warming up", "Make 100 subtitles", "lines", 100),
            New("1000", "\uE945", 0xFFC02E, "Subtitle machine", "Make 1000 subtitles", "lines", 1000),
            New("10000", "\uE734", 0xFF5AA5, "Legend", "Make 10 000 subtitles", "lines", 10000),
            New("song", "\uE8D6", 0xB06CFF, "First song", "Make the subtitles of a song", "songs"),
            New("dj", "\uE7F6", 0x7A5CFF, "DJ", "Make the subtitles of 10 songs", "songs", 10),
            New("scream", "\uE767", 0xFF4040, "AAAAAH!", "Let Magic find a scream", "screams"),
            New("whisper", "\uE74F", 0x8FA8C8, "Shhh", "Let Magic find a whisper", "whispers"),
            New("long", "\uE8AB", 0xFF8A2E, "Looong", "Let Magic find a looong word", "longs"),
            New("bang", "\uE95F", 0xFFD84A, "Bang!", "Put 10 sound words in one file", "sounds", 10),
            New("ears", "\uE73E", 0x3ED6A0, "Good ears", "Pick a word that another whisper heard", "picked"),
            New("detective", "\uE721", 0x2EB8FF, "Detective", "Check 50 marked words", "checked", 50),
            New("names", "\uE716", 0xFF7AC8, "Who's who", "Give 5 people a name and a look", "names", 5),
            New("youtube", "\uE714", 0xFF3030, "On air", "Export a file for YouTube", "youtube"),
            New("world", "\uE774", 0x36C5F0, "World tour", "Translate into 10 languages at once", "languages", 10),
            New("colors", "\uE790", 0xFF9F40, "Rainbow", "Use 10 different presets", "presets", 10),
            New("link", "\uE71B", 0xE05050, "Linked", "Play a YouTube link in the editor", "links"),
            New("folder", "\uE8B7", 0xF0C060, "Marathon", "Let Magic do 3 videos in a row", "folder", 3),
            New("night", "\uE708", 0x6C7CFF, "Night owl", "Save a file after midnight", "night"),
            New("baby", "\uE897", 0xFFB0D0, "Secret", "Nobody knows how to get this one", "secret", 1, true)
        };

        private static Dictionary<string, string> All
        {
            get
            {
                if (_all != null && _from == FileName) return _all;
                _from = FileName;
                _all = new Dictionary<string, string>();
                try
                {
                    if (File.Exists(FileName))
                        foreach (string l in File.ReadAllLines(FileName, Encoding.UTF8))
                        {
                            int i = l.IndexOf('=');
                            if (i > 0) _all[l.Substring(0, i)] = l.Substring(i + 1);
                        }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return _all;
            }
        }

        private static int Number(string key) { string s; return All.TryGetValue(key, out s) ? Math.Max(0, Util.ParseInt(s, 0)) : 0; }

        public static int Count(string counter)
        {
            // Saving a file twice doesn't make more subtitles, so every file has its own number.
            if (counter == "lines") return (int)Math.Min(int.MaxValue, All.Where(p => p.Key.StartsWith("file.")).Sum(p => (long)Math.Max(0, Util.ParseInt(p.Value, 0))));
            if (counter == "files") return All.Count(p => p.Key.StartsWith("file."));
            if (counter == "presets") return All.Count(p => p.Key.StartsWith("preset."));
            return Number("n." + counter);
        }

        /// <summary>The day on which a badge was earned, or null.</summary>
        public static string When(string id) { string s; return All.TryGetValue("got." + id, out s) ? s : null; }

        /// <summary>The first start with badges: the files that are there already count too.</summary>
        public static bool IsNew { get { return !All.ContainsKey("looked"); } }

        private static string Key(string path)
        {
            using (SHA256 sha = SHA256.Create()) return "file." + string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToLowerInvariant())).Take(8).Select(b => b.ToString("x2")));
        }

        /// <summary>One more, or as many as given.</summary>
        public static void Add(string counter, int n = 1) { Change("n." + counter, (Number("n." + counter) + n).ToString(Util.Inv)); }
        /// <summary>For the most at once.</summary>
        public static void Best(string counter, int n) { if (n > Number("n." + counter)) Change("n." + counter, n.ToString(Util.Inv)); }
        public static void Preset(string name) { if (!All.ContainsKey("preset." + name)) Change("preset." + name.Replace("=", "-"), "1"); }

        /// <summary>These files have this many subtitles now.</summary>
        public static void Saved(IEnumerable<KeyValuePair<string, int>> files)
        {
            foreach (KeyValuePair<string, int> f in files.Where(f => f.Value > 0))
            {
                string key = Key(f.Key);
                // Somebody who deletes subtitles later still made them.
                All[key] = Math.Max(f.Value, Number(key)).ToString(Util.Inv);
            }
            Change("looked", "1");
        }

        private static void Change(string key, string value)
        {
            All[key] = value;
            List<Badge> got = List.Where(b => !b.Earned && b.Count >= b.Goal).ToList();
            foreach (Badge b in got) All["got." + b.Id] = DateTime.Now.ToString("yyyy-MM-dd", Util.Inv);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                File.WriteAllLines(FileName, All.Select(p => p.Key + "=" + p.Value), new UTF8Encoding(false));
            }
            // They are only for fun.
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (got.Count > 0 && Got != null) Got(got);
        }

        /// <summary>How many subtitles are in the files of a folder. Reads only, and can be on another thread.</summary>
        public static List<KeyValuePair<string, int>> In(string folder)
        {
            List<KeyValuePair<string, int>> all = new List<KeyValuePair<string, int>>();
            try
            {
                if (!Directory.Exists(folder)) return all;
                foreach (string f in Directory.GetFiles(folder, "*.ass").Take(500)) all.Add(new KeyValuePair<string, int>(f, LinesIn(f)));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return all;
        }

        public static int LinesIn(string file)
        {
            try { return File.ReadLines(file).Count(l => l.StartsWith("Dialogue:")); }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }

        /// <summary>The round picture of a badge.</summary>
        public static FrameworkElement Picture(Badge b, double size, bool earned)
        {
            Grid g = new Grid { Width = size, Height = size };
            Ellipse ring = new Ellipse { StrokeThickness = size / 18 };
            TextBlock icon = new TextBlock { Text = b.Icon, FontSize = size * 0.42, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
            if (earned)
            {
                Color dark = Color.FromRgb((byte)(b.Color.R * 0.55), (byte)(b.Color.G * 0.55), (byte)(b.Color.B * 0.55));
                ring.Fill = new LinearGradientBrush(b.Color, dark, 60);
                ring.Stroke = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255));
                icon.Foreground = Brushes.White;
                if (FancyLook.On) ring.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = b.Color, BlurRadius = size / 4, ShadowDepth = 0, Opacity = 0.75 };
            }
            else
            {
                ring.SetResourceReference(Shape.FillProperty, "Field");
                ring.SetResourceReference(Shape.StrokeProperty, "Line");
                icon.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
                icon.Opacity = 0.55;
            }
            g.Children.Add(ring);
            g.Children.Add(icon);
            return g;
        }
    }

    /// <summary>All badges, the ones you have and the ones you can still get.</summary>
    public class BadgesWindow : Window
    {
        public BadgesWindow()
        {
            Title = "Badges";
            SetResourceReference(TextBlock.ForegroundProperty, "Text");
            Width = 728; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            MaxHeight = SystemParameters.WorkArea.Height;
            DockPanel root = new DockPanel { Margin = new Thickness(18, 16, 18, 14) };
            int have = Badges.List.Count(b => b.Earned), made = Badges.Count("lines");
            TextBlock head = new TextBlock { Text = have + " of " + Badges.List.Length + " badges" + (made > 0 ? ", and " + made.ToString("N0", Util.Inv).Replace(",", " ") + (made == 1 ? " subtitle" : " subtitles") + " made" : ""), FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 8) };
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);
            DockPanel bottom = new DockPanel { Margin = new Thickness(4, 10, 0, 0) };
            Button close = new Button { Content = "Close", MinWidth = 84, IsCancel = true, IsDefault = true };
            DockPanel.SetDock(close, Dock.Right);
            CheckBox tell = new CheckBox { Content = "Tell me when I earn one", IsChecked = AppSettings.Get("badges", "1") == "1", VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            tell.Click += delegate { AppSettings.Set("badges", tell.IsChecked == true ? "1" : "0"); };
            bottom.Children.Add(close);
            bottom.Children.Add(tell);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);
            WrapPanel all = new WrapPanel();
            foreach (Badge b in Badges.List) all.Children.Add(Tile(b));
            root.Children.Add(new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            Content = root;
        }

        private static FrameworkElement Tile(Badge b)
        {
            bool earned = b.Earned;
            StackPanel p = new StackPanel { Width = 116, Margin = new Thickness(6, 8, 6, 6) };
            p.Children.Add(Badges.Picture(b, 50, earned));
            TextBlock name = new TextBlock { Text = b.Name, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            if (!earned) name.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            p.Children.Add(name);
            string text = earned && b.Secret ? "You found it!" : b.What;
            TextBlock what = new TextBlock { Text = text, FontSize = 11, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Height = 30, LineHeight = 14 };
            what.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            p.Children.Add(what);
            string when = Badges.When(b.Id);
            DateTime day;
            string last = earned ? DateTime.TryParse(when, Util.Inv, System.Globalization.DateTimeStyles.None, out day) ? day.ToString("d MMM yyyy", Util.Inv) : "" : b.Goal > 1 ? b.Count.ToString("N0", Util.Inv).Replace(",", " ") + " of " + b.Goal.ToString("N0", Util.Inv).Replace(",", " ") : "";
            TextBlock state = new TextBlock { Text = last, FontSize = 11, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
            state.SetResourceReference(TextBlock.ForegroundProperty, earned ? "Accent" : "Text");
            p.Children.Add(state);
            AutomationProperties.SetName(p, b.Name + ": " + text + (earned ? ". You have it." : ". " + last));
            Border card = new Border { Child = p, Margin = new Thickness(2) };
            card.SetResourceReference(Border.CornerRadiusProperty, "RoundField");
            if (earned) card.Background = new SolidColorBrush(Color.FromArgb(20, b.Color.R, b.Color.G, b.Color.B));
            return card;
        }
    }

    /// <summary>A small card that says which badge you just got. It goes away by itself and never takes the keyboard.</summary>
    public class BadgeCard : Border
    {
        public BadgeCard(List<Badge> got)
        {
            HorizontalAlignment = HorizontalAlignment.Right;
            VerticalAlignment = VerticalAlignment.Bottom;
            Margin = new Thickness(0, 0, 14, 42);
            CornerRadius = new CornerRadius(12);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(14, 12, 20, 12);
            Cursor = Cursors.Hand;
            SetResourceReference(BackgroundProperty, "Panel");
            BorderBrush = new SolidColorBrush(got[0].Color);
            SetResourceReference(TextBlock.ForegroundProperty, "Text");
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5 };
            StackPanel p = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (Badge b in got.Take(4)) { FrameworkElement x = Badges.Picture(b, 40, true); x.Margin = new Thickness(0, 0, 8, 0); p.Children.Add(x); }
            StackPanel t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            t.Children.Add(new TextBlock { Text = got.Count == 1 ? "New badge: " + got[0].Name : got.Count + " new badges!", FontSize = 15, FontWeight = FontWeights.SemiBold });
            TextBlock what = new TextBlock { Text = got.Count > 1 ? "Click to see them" : got[0].Secret ? "You found the secret one!" : got[0].What, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
            what.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            t.Children.Add(what);
            p.Children.Add(t);
            Child = p;
            AutomationProperties.SetName(this, string.Join(", ", t.Children.OfType<TextBlock>().Select(x => x.Text)));
            if (FancyLook.On && FancyLook.Motion && SystemParameters.ClientAreaAnimation)
            {
                TranslateTransform move = new TranslateTransform(0, 30);
                RenderTransform = move;
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase() });
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
            }
        }
    }

    public partial class MainWindow
    {
        private BadgeCard _badgeCard;
        private readonly DispatcherTimer _badgeTime = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };

        private void WireBadges()
        {
            Get<Button>("BadgeBtn").Click += delegate { ShowBadges(); };
            _badgeTime.Tick += delegate { HideBadge(); };
            Badges.Got += TellBadge;
            Closed += delegate { Badges.Got -= TellBadge; };
            Loaded += delegate
            {
                if (!Badges.IsNew) return;
                string folder = AppSettings.SubtitleFolder;
                Task.Factory.StartNew(() => Badges.In(folder)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => { if (t.Exception == null) Badges.Saved(t.Result); }), DispatcherPriority.ApplicationIdle));
            };
        }

        private void ShowBadges()
        {
            HideBadge();
            Pause();
            new BadgesWindow { Owner = this }.ShowDialog();
        }

        private void TellBadge(List<Badge> got)
        {
            if (AppSettings.Get("badges", "1") != "1") return;
            HideBadge();
            _badgeCard = new BadgeCard(got);
            _badgeCard.MouseLeftButtonUp += delegate { ShowBadges(); };
            Grid.SetRowSpan(_badgeCard, 99);
            Panel.SetZIndex(_badgeCard, 890);
            ((Grid)_root).Children.Add(_badgeCard);
            _badgeTime.Start();
        }

        private void HideBadge()
        {
            _badgeTime.Stop();
            if (_badgeCard != null) ((Grid)_root).Children.Remove(_badgeCard);
            _badgeCard = null;
        }

        /// <summary>After saving: everything that can be seen in the file.</summary>
        private void CountSaved(string path)
        {
            List<string> texts = _doc.Lines.Where(l => !l.IsComment).Select(l => Util.StripTags(l.Text).Replace("\\N", " ").Replace('\n', ' ').Trim()).Where(t => t.Length > 0).ToList();
            // A new file with only the example in it is nothing yet.
            if (texts.Count == 0 || OnlySampleLine) return;
            Badges.Saved(new[] { new KeyValuePair<string, int>(path, texts.Count) });
            Badges.Best("sounds", texts.Count(t => t.StartsWith("[") && t.EndsWith("]")));
            Badges.Best("names", Names.All.Count());
            if (DateTime.Now.Hour < 5) Badges.Best("night", 1);
            if (texts.Any(t => t.Contains("BABY WITH A GUN"))) Badges.Best("secret", 1);
        }

        /// <summary>After the big button: what was found in the video.</summary>
        private static void CountMagic(SpeechResult r, MagicOptions o)
        {
            if (o.Songs && r.Segments.Any(s => s.Sung)) Badges.Add("songs");
            if (o.Shouts && r.Segments.Any(s => s.Shout >= Maker.Loud)) Badges.Add("screams");
            if (o.Whispers && r.Segments.Any(s => s.Whisper)) Badges.Add("whispers");
            if (o.Long && r.Segments.Any(s => s.Words.Any(w => w.Held > 0))) Badges.Add("longs");
        }
    }
}
