using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace YTColorSubtitles
{
    /// <summary>The first thing somebody sees: what do you want to make? It lies over the editor and goes away with the first choice.</summary>
    public class StartPage : Border
    {
        public event Action Magic, Song, Open, Link, Tour, Closed;
        /// <summary>Another language was chosen.</summary>
        public event Action<string> Speak;
        public event Action<string> Recent;
        private const int OnePage = 4;
        private int _page;
        private readonly StackPanel _recent = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };

        /// <param name="files">The last files, newest first.</param>
        /// <param name="newHere">Somebody who has never used the app: the tutorial is offered in color.</param>
        public StartPage(IEnumerable<string> files, bool newHere)
        {
            SetResourceReference(BackgroundProperty, "Panel");
            SetResourceReference(TextBlock.ForegroundProperty, "Text");
            Focusable = true;
            FocusVisualStyle = null;
            AutomationProperties.SetName(this, "Start page");
            StackPanel all = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(20) };
            StackPanel head = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 22) };
            ImageSource logo = Logo(128);
            if (logo != null) head.Children.Add(new Image { Source = logo, Width = 58, Height = 58, Margin = new Thickness(0, 0, 16, 0) });
            StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = "What do you want to make?", FontSize = 26, FontWeight = FontWeights.SemiBold });
            TextBlock sub = new TextBlock { Text = newHere ? "Welcome to " + Setup.AppName + "! Pick one, you can always change your mind." : "Nice to see you again!", FontSize = 14, Margin = new Thickness(1, 3, 0, 0) };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            words.Children.Add(sub);
            head.Children.Add(words);
            all.Children.Add(head);

            StackPanel cards = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            cards.Children.Add(Card("\u2728", false, "#FF3D8B", "#8A6BFF", "Subtitles for a video", "Pick a video, and the app writes everything by itself", () => Fire(Magic)));
            cards.Children.Add(Card("\uE8D6", true, "#8A6BFF", "#2FC8FF", "Lyrics for a song", "Every word lights up when it is sung", () => Fire(Song)));
            cards.Children.Add(Card("\uE838", true, "#FFB02E", "#FF6A3D", "Open my subtitles", "Go on with something you saved", () => Fire(Open)));
            all.Children.Add(cards);

            WrapPanel more = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
            Button tour = Small("\uE897", "Show me around", () => Fire(Tour));
            if (newHere) tour.SetResourceReference(StyleProperty, "Primary");
            more.Children.Add(tour);
            more.Children.Add(Small("\uE71B", "Play a YouTube link", () => Fire(Link)));
            more.Children.Add(Small("\uE70F", "Write them myself", () => Fire(Closed)));
            all.Children.Add(more);
            Fill(files);
            all.Children.Add(_recent);

            CheckBox show = new CheckBox { Content = "Show this page when the app starts", IsChecked = AppSettings.ShowStart, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0) };
            show.Click += delegate { AppSettings.ShowStart = show.IsChecked == true; };
            StackPanel bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0) };
            show.Margin = new Thickness(0, 0, 26, 0);
            show.VerticalAlignment = VerticalAlignment.Center;
            bottom.Children.Add(show);
            ComboBox speaks = SettingsWindow.LanguageBox();
            speaks.SelectionChanged += delegate { if (Speak != null) Speak((string)((ComboBoxItem)speaks.SelectedItem).Tag); };
            bottom.Children.Add(speaks);
            all.Children.Add(bottom);
            Child = new Viewbox { Child = all, StretchDirection = StretchDirection.DownOnly };
            PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape) { e.Handled = true; Fire(Closed); } };
            Loaded += delegate { Focus(); };
            if (FancyLook.On && FancyLook.Motion && SystemParameters.ClientAreaAnimation) BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        }

        private static void Fire(Action a) { if (a != null) a(); }

        /// <summary>The logo of the app, in the size that fits best.</summary>
        public static ImageSource Logo(int size)
        {
            using (Stream s = typeof(StartPage).Assembly.GetManifestResourceStream("app.ico"))
            {
                if (s == null) return null;
                BitmapDecoder d = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                return d.Frames.OrderBy(f => f.PixelWidth).FirstOrDefault(f => f.PixelWidth >= size) ?? d.Frames.OrderByDescending(f => f.PixelWidth).First();
            }
        }

        private static Button Card(string icon, bool symbol, string from, string to, string title, string text, Action act)
        {
            StackPanel p = new StackPanel { Width = 196, Margin = new Thickness(6, 14, 6, 14) };
            Border round = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(20), HorizontalAlignment = HorizontalAlignment.Center, Background = new LinearGradientBrush(Ui.Hex(from), Ui.Hex(to), 55) };
            TextBlock i = new TextBlock { Text = icon, FontSize = 32, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (symbol) i.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
            round.Child = i;
            p.Children.Add(round);
            p.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 4) });
            TextBlock t = new TextBlock { Text = text, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Height = 54 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            p.Children.Add(t);
            Button b = new Button { Content = p, Margin = new Thickness(8), Padding = new Thickness(10, 4, 10, 4) };
            AutomationProperties.SetName(b, title);
            b.Click += delegate { act(); };
            return b;
        }

        private static Button Small(string icon, string text, Action act)
        {
            StackPanel p = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock i = new TextBlock { Text = icon, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) };
            i.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
            p.Children.Add(i);
            p.Children.Add(new TextBlock { Text = text });
            Button b = new Button { Content = p, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(5) };
            AutomationProperties.SetName(b, text);
            b.Click += delegate { act(); };
            return b;
        }

        private void Fill(IEnumerable<string> files)
        {
            _recent.Children.Clear();
            List<string> every = files.ToList();
            int pages = (every.Count + OnePage - 1) / OnePage;
            _page = Math.Max(0, Math.Min(pages - 1, _page));
            List<string> all = every.Skip(_page * OnePage).Take(OnePage).ToList();
            if (all.Count == 0) return;
            _recent.Children.Add(new TextBlock { Text = "Your projects", FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 5) });
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (string f in all)
            {
                string file = f;
                ProjectCard card = new ProjectCard(file);
                card.Chosen += delegate { if (Recent != null) Recent(file); };
                card.Gone += delegate { LastFiles.Forget(file); Fill(LastFiles.All); };
                card.Read(file);
                row.Children.Add(card);
            }
            if (pages < 2) { _recent.Children.Add(row); return; }
            // As wide as a full page, so the arrows never move away from the mouse.
            row.MinWidth = OnePage * (ProjectCard.Wide + 14);
            row.HorizontalAlignment = HorizontalAlignment.Left;
            StackPanel line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            line.Children.Add(Arrow("\uE76B", "Newer projects", _page > 0, -1));
            line.Children.Add(row);
            line.Children.Add(Arrow("\uE76C", "Older projects", _page < pages - 1, 1));
            _recent.Children.Add(line);
            StackPanel dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            for (int i = 0; i < pages; i++)
            {
                Border dot = new Border { Width = i == _page ? 18 : 7, Height = 7, CornerRadius = new CornerRadius(3.5), Margin = new Thickness(3, 0, 3, 0) };
                dot.SetResourceReference(BackgroundProperty, i == _page ? "Accent" : "Hover");
                dots.Children.Add(dot);
            }
            _recent.Children.Add(dots);
            if (_turned != 0 && FancyLook.On && FancyLook.Motion && SystemParameters.ClientAreaAnimation)
            {
                TranslateTransform move = new TranslateTransform();
                row.RenderTransform = move;
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(60 * _turned, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                row.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
            }
            _turned = 0;
        }

        private int _turned;

        private Button Arrow(string icon, string name, bool on, int step)
        {
            Button b = new Button { Content = icon, Width = 38, Height = 38, Padding = new Thickness(0), FontSize = 14, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = name, IsEnabled = on, Opacity = on ? 1 : 0.35 };
            b.SetResourceReference(Control.FontFamilyProperty, "Icons");
            AutomationProperties.SetName(b, name);
            b.Click += delegate
            {
                _page += step;
                _turned = step;
                Fill(LastFiles.All);
                // The new arrow gets the focus, so the keyboard can go on.
                Button again = ((StackPanel)_recent.Children[1]).Children.OfType<Button>().FirstOrDefault(x => AutomationProperties.GetName(x) == name);
                if (again != null && again.IsEnabled) again.Focus();
            };
            return b;
        }
    }
    /// <summary>The files that were open last.</summary>
    public static class LastFiles
    {
        private const int Most = 24;

        /// <summary>Newest first, and only the ones that are still there.</summary>
        public static List<string> All
        {
            get { return AppSettings.Get("lastfiles", AppSettings.LastFile).Split('|').Where(f => f.Length > 0 && File.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
        }

        /// <summary>Takes a file off the list. The file itself stays where it is.</summary>
        public static void Forget(string path)
        {
            AppSettings.Set("lastfiles", string.Join("|", AppSettings.Get("lastfiles", "").Split('|').Where(f => f.Length > 0 && !string.Equals(f, path, StringComparison.OrdinalIgnoreCase))));
        }

        public static void Add(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            List<string> all = AppSettings.Get("lastfiles", "").Split('|').Where(f => f.Length > 0 && !string.Equals(f, path, StringComparison.OrdinalIgnoreCase)).ToList();
            all.Insert(0, path);
            AppSettings.Set("lastfiles", string.Join("|", all.Take(Most)));
        }
    }

    public partial class MainWindow
    {
        private StartPage _start;
        public bool HasStartPage { get { return _start != null; } }

        public void ShowStart(bool newHere)
        {
            HideStart();
            Pause();
            _start = new StartPage(LastFiles.All, newHere);
            _start.Closed += HideStart;
            // It goes away first, so that the windows open over the editor.
            _start.Magic += delegate { HideStart(); MakeAll(_mediaPath == null ? new string[0] : new[] { _mediaPath }); };
            _start.Song += delegate { HideStart(); if (_mediaPath == null) OpenVideo(); if (_mediaPath != null) MakeSong(); };
            _start.Open += delegate { HideStart(); OpenFile(); };
            _start.Link += delegate { HideStart(); AskLink(null); };
            _start.Tour += delegate { HideStart(); StartTour(); };
            _start.Speak += code => { if (SettingsWindow.ChooseLanguage(this, code)) StartAgain(); };
            _start.Recent += f => { HideStart(); OpenAny(f); };
            Grid.SetRowSpan(_start, 99);
            Grid.SetColumnSpan(_start, 99);
            Panel.SetZIndex(_start, 700);
            ((Grid)_root).Children.Add(_start);
        }

        private void HideStart()
        {
            if (_start == null) return;
            ((Grid)_root).Children.Remove(_start);
            _start = null;
            List.Focus();
        }
    }
}
