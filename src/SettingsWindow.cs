using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace YTColorSubtitles
{
    /// <summary>The choices from the settings window. They are kept in a small text file, one "name=value" per line.</summary>
    public static class AppSettings
    {
        // Not a constant, so the tests don't touch the real settings.
        public static string FileName = Path.Combine(SpeechTools.Root, "settings.txt");

        public static string Get(string name, string fallback)
        {
            try
            {
                if (File.Exists(FileName))
                    foreach (string line in File.ReadAllLines(FileName))
                        if (line.StartsWith(name + "=", StringComparison.Ordinal)) return line.Substring(name.Length + 1);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return fallback;
        }

        public static void Set(string name, string value)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                List<string> lines = File.Exists(FileName) ? File.ReadAllLines(FileName).Where(l => !l.StartsWith(name + "=", StringComparison.Ordinal)).ToList() : new List<string>();
                lines.Add(name + "=" + value);
                File.WriteAllLines(FileName, lines);
            }
            // A choice that can't be remembered is no reason to stop working.
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static bool LookForUpdates { get { return Get("updates", "1") == "1"; } set { Set("updates", value ? "1" : "0"); } }
        public static bool ShowSound { get { return Get("sound", "1") == "1"; } set { Set("sound", value ? "1" : "0"); } }
        public static bool ReopenLast { get { return Get("reopen", "0") == "1"; } set { Set("reopen", value ? "1" : "0"); } }
        public static string LastFile { get { return Get("last", ""); } set { Set("last", value ?? ""); LastFiles.Add(value); } }
        /// <summary>The page with the big buttons at the start.</summary>
        public static bool ShowStart { get { return Get("start", "1") == "1"; } set { Set("start", value ? "1" : "0"); } }
        /// <summary>Whether an exported .srt file gets the colors of the text. Many programs would show those codes as text, so normally not.</summary>
        public static bool SrtColors { get { return Get("srtcolors", "0") == "1"; } set { Set("srtcolors", value ? "1" : "0"); } }
        public static bool NewIsCrew { get { return Get("new", "normal") == "dream"; } set { Set("new", value ? "dream" : "normal"); } }

        /// <summary>The folder that Save, Export and Open start in: "Subtitles" where the app is installed, unless another one was chosen.</summary>
        public static string SubtitleFolder
        {
            get
            {
                string own = Get("folder", "");
                return own.Length > 0 ? own : Setup.RunsInstalled ? Setup.SubtitlesIn(Setup.Dir) : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }
            // The normal folder isn't written down, so it follows the app when that moves.
            set { Set("folder", Setup.RunsInstalled && Setup.SameFolder(value, Setup.SubtitlesIn(Setup.Dir)) ? "" : value); }
        }

        /// <summary>How long a new line is, in milliseconds.</summary>
        public static int NewLineMs
        {
            get { return Math.Max(500, Math.Min(10000, Util.ParseInt(Get("length", "2000"), 2000))); }
            set { Set("length", value.ToString(Util.Inv)); }
        }
    }

    /// <summary>Settings for the installation, updates and new files. Every choice counts right away.</summary>
    public partial class SettingsWindow : DarkWindow
    {
        public enum Next { Nothing, Update, Move, Uninstall, Tour, Restart }

        private static readonly int[] Lengths = { 1000, 1500, 2000, 3000, 4000, 5000 };
        private readonly StackPanel _all = new StackPanel();

        /// <summary>What has to happen after this window closes, because it closes the whole app or asks more questions.</summary>
        public Next Then { get; private set; }
        public string MoveTo { get; private set; }

        public SettingsWindow()
        {
            Title = "Settings";
            Width = 580; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            MaxHeight = SystemParameters.WorkArea.Height;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _into = _look;
            FillStyle(Section("\uE771", "Style"));
            FillColors(Section("\uE790", "Colors"));
            FillGlow(Section("\uE706", "Glow"));
            _into = _app;
            FillInstallation(Section("\uE896", "Installation"));
            FillUpdates(Section("\uE895", "Updates"));
            FillNew(Section("\uE8A5", "Files and new lines"));
            FillSpeech(Section("\uEDA2", "Space on your drive"));
            _into = _about;
            FillAbout();

            Button close = new Button { Content = "Close", MinWidth = 96, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0), IsCancel = true, IsDefault = true };
            close.Click += delegate { Close(); };
            DockPanel root = new DockPanel { Margin = new Thickness(18, 16, 18, 16) };
            DockPanel.SetDock(close, Dock.Bottom);
            root.Children.Add(close);
            // Two pages, so nobody has to scroll far.
            StackPanel pages = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            ToggleButton[] tabs = { Page("Look"), Page("App and files"), Page("About") };
            StackPanel[] parts = { _look, _app, _about };
            Action<int> turn = page =>
            {
                _page = page;
                for (int i = 0; i < tabs.Length; i++)
                {
                    tabs[i].IsChecked = i == page;
                    parts[i].Visibility = i == page ? Visibility.Visible : Visibility.Collapsed;
                }
            };
            for (int i = 0; i < tabs.Length; i++)
            {
                int page = i;
                tabs[i].Click += delegate { turn(page); };
                pages.Children.Add(tabs[i]);
            }
            DockPanel.SetDock(pages, Dock.Top);
            root.Children.Add(pages);
            _all.Children.Add(_look);
            _all.Children.Add(_app);
            _all.Children.Add(_about);
            turn(_page);
            root.Children.Add(new ScrollViewer { Content = _all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            Content = root;
        }

        private readonly StackPanel _look = new StackPanel(), _app = new StackPanel(), _about = new StackPanel();
        private StackPanel _into;
        /// <summary>The page that was open the last time.</summary>
        private static int _page;

        private static ToggleButton Page(string name)
        {
            ToggleButton b = new ToggleButton { Content = name, MinWidth = 110, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 6, 0) };
            AutomationProperties.SetName(b, "Page " + name);
            return b;
        }

        // ---------------------------------------------------------------- The parts

        private readonly ColorPopup _picker = new ColorPopup();
        private readonly System.Windows.Threading.DispatcherTimer _paint = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        private System.Windows.Media.Color _background, _accent;

        private void FillColors(StackPanel p)
        {
            _background = Look.Background;
            _accent = Look.Accent;
            TextBlock name = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            Border back = Chip(), mark = Chip(), second = Chip();
            _showColors = () =>
            {
                name.Text = Look.Name;
                back.Background = Ui.Brush(_background);
                mark.Background = Ui.Brush(_accent);
                second.Background = Ui.Brush(Look.Second(_accent));
                _light.Background = Ui.Brush(FancyLook.OwnColor ?? _accent);
            };
            Action show = _showColors;
            // While a color is dragged, painting the whole app for every step would be too much.
            Action paint = () =>
            {
                if (_strength != null) FancyLook.Strength = _strength.Value;
                _strength = null;
                Look.Apply(_background, _accent);
                Look.Save();
            };
            _paint.Tick += delegate { _paint.Stop(); paint(); show(); };
            Action<System.Windows.Media.Color, System.Windows.Media.Color> use = (b, a) => { _background = b; _accent = a; show(); _paint.Stop(); _paint.Start(); };

            WrapPanel dots = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
            foreach (Look.Theme theme in Look.Themes)
            {
                Look.Theme t = theme;
                System.Windows.Media.LinearGradientBrush two = new System.Windows.Media.LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                foreach (KeyValuePair<double, System.Windows.Media.Color> s in new[] { new KeyValuePair<double, System.Windows.Media.Color>(0, t.Background), new KeyValuePair<double, System.Windows.Media.Color>(0.55, t.Background), new KeyValuePair<double, System.Windows.Media.Color>(0.56, t.Accent), new KeyValuePair<double, System.Windows.Media.Color>(1, t.Accent) })
                    two.GradientStops.Add(new System.Windows.Media.GradientStop(s.Value, s.Key));
                Button b = new Button { Background = two, Width = 28, Height = 28, ToolTip = t.Name };
                b.SetResourceReference(StyleProperty, "Dot");
                b.Width = b.Height = 28;
                b.Margin = new Thickness(0, 0, 7, 7);
                AutomationProperties.SetName(b, "Theme " + t.Name);
                b.Click += delegate { Look.OwnSecond = null; use(t.Background, t.Accent); };
                dots.Children.Add(b);
            }
            dots.Children.Add(name);
            p.Children.Add(dots);

            Button background = Pick(back), accent = Pick(mark), blend = Pick(second);
            blend.Click += delegate { _picker.Open(blend, Look.Second(_accent), false, c => { Look.OwnSecond = c; use(_background, _accent); }, "Choose it for me", () => { Look.OwnSecond = null; use(_background, _accent); }); };
            background.Click += delegate { _picker.Open(background, _background, false, c => use(c, _accent), null, null); };
            accent.Click += delegate { _picker.Open(accent, _accent, false, c => use(_background, c), null, null); };
            DockPanel one = Row("Background", "", background), other = Row("Buttons and marks", "", accent);
            AutomationProperties.SetName(background, "Background color");
            AutomationProperties.SetName(accent, "Color of buttons and marks");
            p.Children.Add(one);
            p.Children.Add(other);
            DockPanel third = Row("Buttons blend into", "", blend);
            AutomationProperties.SetName(blend, "Second color of the buttons");
            p.Children.Add(third);
            p.Children.Add(Tick("Show the colored line at the top", Look.ShowLine, on => Look.ShowLine = on));
            Button normal = new Button { Content = "Back to normal", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            normal.Click += delegate { Look.OwnSecond = null; use(Look.Start.Background, Look.Start.Accent); };
            p.Children.Add(normal);
            Closed += delegate { if (_paint.IsEnabled) { _paint.Stop(); paint(); } };
            show();
        }

        private readonly Border _light = Chip();
        private Action _showColors;

        private void FillGlow(StackPanel p)
        {
            Slider strength = new Slider { Width = 170, Minimum = FancyLook.Weakest * 100, Maximum = FancyLook.Strongest * 100, VerticalAlignment = VerticalAlignment.Center };
            TextBlock value = new TextBlock { Width = 44, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            value.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            StackPanel both = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            both.Children.Add(strength);
            both.Children.Add(value);
            AutomationProperties.SetName(strength, "Strength of the glow");
            DockPanel row = new DockPanel { Margin = new Thickness(0, 6, 0, 5) };
            row.Children.Add(new TextBlock { Text = "Strength", Width = 220, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(both);

            Button light = Pick(_light);
            light.Click += delegate
            {
                _picker.Open(light, FancyLook.LightColor, false, c => { FancyLook.OwnColor = c; Repaint(); }, "Same as the buttons", () => { FancyLook.OwnColor = null; Repaint(); });
            };
            DockPanel color = Row("Color of the light", "", light);
            AutomationProperties.SetName(light, "Color of the light");

            StackPanel parts = new StackPanel();
            parts.Children.Add(row);
            parts.Children.Add(color);
            CheckBox sound = Tick("The light moves with the sound of the video", FancyLook.WithSound, on => FancyLook.WithSound = on);
            CheckBox around = Tick("The color of the subtitle shines around the video", FancyLook.AroundVideo, on => FancyLook.AroundVideo = on);
            CheckBox mouse = Tick("The edges light up near the mouse", FancyLook.AtMouse, on => FancyLook.AtMouse = on);
            CheckBox motion = Tick("Panels slide in and colors change softly", FancyLook.Motion, on => FancyLook.Motion = on);
            foreach (CheckBox c in new[] { sound, around, mouse, motion }) parts.Children.Add(c);
            if (!SystemParameters.ClientAreaAnimation)
            {
                TextBlock why = Small("Animations are turned off in Windows on this PC. This turns them on only for this app.");
                why.Margin = new Thickness(25, 1, 0, 0);
                parts.Children.Add(why);
            }
            Action enable = () => { parts.IsEnabled = FancyLook.On; parts.Opacity = FancyLook.On ? 1 : 0.45; };
            CheckBox all = Tick("Glow and motion", FancyLook.On, on => { FancyLook.On = on; enable(); });
            p.Children.Add(all);
            p.Children.Add(parts);

            bool filling = true;
            strength.ValueChanged += delegate
            {
                value.Text = Math.Round(strength.Value) + "%";
                if (filling) return;
                // The file is only written when the slider stands still for a moment.
                _strength = strength.Value / 100;
                Repaint();
            };
            Action fill = () =>
            {
                filling = true;
                strength.Value = Math.Round((FancyLook.On ? FancyLook.Strength : Util.ParseNum(AppSettings.Get("glow", "100"), 100) / 100) * 100);
                filling = false;
                all.IsChecked = FancyLook.On;
                sound.IsChecked = FancyLook.WithSound;
                around.IsChecked = FancyLook.AroundVideo;
                mouse.IsChecked = FancyLook.AtMouse;
                enable();
            };
            fill();
            Button normal = new Button { Content = "Normal glow", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            normal.Click += delegate
            {
                FancyLook.Reset();
                _strength = null;
                fill();
                Repaint();
            };
            p.Children.Add(normal);
        }

        private double? _strength;

        /// <summary>Shows a new color or strength in a moment, together with what still comes.</summary>
        private void Repaint()
        {
            _showColors();
            _paint.Stop();
            _paint.Start();
        }

        private static Border Chip()
        {
            return new Border { Width = 34, Height = 16, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(Ui.Hex("#8A8A8A")), Margin = new Thickness(0, 0, 8, 0) };
        }

        private static Button Pick(Border chip)
        {
            StackPanel s = new StackPanel { Orientation = Orientation.Horizontal };
            s.Children.Add(chip);
            s.Children.Add(new TextBlock { Text = "Change" });
            return new Button { Content = s };
        }

        private void FillInstallation(StackPanel p)
        {
            if (!Setup.RunsInstalled)
            {
                p.Children.Add(Small("This copy isn't installed. It runs from " + Path.GetDirectoryName(Setup.Self) + ". Run the setup file to install it."));
                return;
            }
            Button move = new Button { Content = "Move" };
            move.ToolTip = "Put the app in another folder. It closes for a moment and opens again.";
            move.Click += delegate
            {
                string picked = FolderPicker.Show(this, Lang.T("Choose where to put " + Setup.AppName), Setup.Dir), folder;
                if (picked == null) return;
                string problem = Setup.CheckFolder(Setup.OwnFolder(picked), out folder);
                if (problem != null) { Dialog.Show(this, "This folder can't be used", problem, "OK"); return; }
                if (Setup.SameFolder(folder, Setup.Dir)) return;
                MoveTo = folder;
                Leave(Next.Move);
            };
            p.Children.Add(Row("Folder", Setup.Dir, move));
            p.Children.Add(Tick("Shortcut on the desktop", Setup.HasShortcut(Setup.DesktopDir), on => Setup.SetShortcut(Setup.DesktopDir, on)));
            p.Children.Add(Tick("Shortcut in the Start menu", Setup.HasShortcut(Setup.StartMenuDir), on => Setup.SetShortcut(Setup.StartMenuDir, on)));
            p.Children.Add(Tick("Show this app under \"Open with\" for subtitle files", Setup.HasOpenWith, on => Setup.SetOpenWith(on)));
            p.Children.Add(Tick("The ColorSubs extension in your browser may get subtitles from this app", BrowserLink.IsOn, BrowserLink.Set));
            Button remove = new Button { Content = "Uninstall", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            remove.Click += delegate { Leave(Next.Uninstall); };
            p.Children.Add(remove);
        }

        private void FillUpdates(StackPanel p)
        {
            Button check = new Button { Content = "Check now" };
            check.Click += delegate { Leave(Next.Update); };
            p.Children.Add(Row("Version", Setup.Version.ToString(), check));
            p.Children.Add(Tick("Look for a new version when the app starts", AppSettings.LookForUpdates, on => AppSettings.LookForUpdates = on));
        }

        private void FillNew(StackPanel p)
        {
            Button choose = new Button { Content = "Choose" }, open = new Button { Content = "Open", Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel where = Row("Save in", AppSettings.SubtitleFolder, choose);
            TextBlock shown = where.Children.OfType<TextBlock>().Last();
            AutomationProperties.SetName(open, "Save in: Open");
            DockPanel.SetDock(open, Dock.Right);
            where.Children.Insert(1, open);
            choose.Click += delegate
            {
                string picked = FolderPicker.Show(this, Lang.T("Choose where to save your subtitles"), AppSettings.SubtitleFolder), folder;
                if (picked == null) return;
                string problem = Setup.CheckFolder(picked, out folder);
                if (problem != null) { Dialog.Show(this, "This folder can't be used", problem, "OK"); return; }
                AppSettings.SubtitleFolder = folder;
                shown.Text = AppSettings.SubtitleFolder;
            };
            open.Click += delegate
            {
                try { Directory.CreateDirectory(AppSettings.SubtitleFolder); Process.Start("explorer.exe", "\"" + AppSettings.SubtitleFolder + "\""); }
                catch (Exception ex) { Dialog.Show(this, "The folder can't be opened", ex.Message, "OK"); }
            };
            p.Children.Add(where);
            ComboBox look = new ComboBox { Width = 210 };
            look.Items.Add("Normal subtitles");
            look.Items.Add(CrewPreset.Name);
            look.SelectedIndex = AppSettings.NewIsCrew ? 1 : 0;
            look.SelectionChanged += delegate { AppSettings.NewIsCrew = look.SelectedIndex == 1; };
            p.Children.Add(Row("New files start with", "", look));
            ComboBox length = new ComboBox { Width = 210 };
            foreach (int ms in Lengths) length.Items.Add(Util.Num(ms / 1000.0) + (ms == 1000 ? " second" : " seconds"));
            length.SelectedIndex = Math.Max(0, Array.IndexOf(Lengths, Lengths.OrderBy(x => Math.Abs(x - AppSettings.NewLineMs)).First()));
            length.SelectionChanged += delegate { AppSettings.NewLineMs = Lengths[length.SelectedIndex]; };
            p.Children.Add(Row("A new line lasts", "", length));
            p.Children.Add(Tick("Show the sound of the video on the timeline", AppSettings.ShowSound, on => AppSettings.ShowSound = on));
            ComboBox speaks = LanguageBox();
            speaks.SelectionChanged += delegate { if (ChooseLanguage(this, (string)((ComboBoxItem)speaks.SelectedItem).Tag)) Leave(Next.Restart); };
            p.Children.Add(Row("Language of the app", "", speaks));
            p.Children.Add(Tick("Show the start page when the app starts", AppSettings.ShowStart, on => AppSettings.ShowStart = on));
            p.Children.Add(Tick("Open my last file when the app starts", AppSettings.ReopenLast, on => AppSettings.ReopenLast = on));
        }

        private void FillSpeech(StackPanel p)
        {
            Button open = new Button { Content = "Open folder", IsEnabled = Directory.Exists(SpeechTools.Root) };
            open.Click += delegate { Process.Start("explorer.exe", "\"" + SpeechTools.Root + "\""); };
            DockPanel row = Row("Speech files", "Counting", open);
            TextBlock size = row.Children.OfType<TextBlock>().Last();
            p.Children.Add(row);
            Button clear = new Button { Content = "Delete" };
            Func<string> copies = () => MediaCopy.Size() > 0 ? SpeechTools.Size(MediaCopy.Size()) + ", made for videos Windows can't play" : "None";
            DockPanel row2 = Row("Video copies", copies(), clear);
            clear.Click += delegate { MediaCopy.DeleteAll(); row2.Children.OfType<TextBlock>().Last().Text = copies(); };
            p.Children.Add(row2);
            Task.Factory.StartNew(() =>
            {
                try { return Directory.Exists(SpeechTools.Root) ? new DirectoryInfo(SpeechTools.Root).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => !f.FullName.StartsWith(MediaCopy.Folder, StringComparison.OrdinalIgnoreCase)).Sum(f => f.Length) : 0; }
                // Speech to text may be working in there right now.
                catch (IOException) { return -1; }
                catch (UnauthorizedAccessException) { return -1; }
            }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
                size.Text = t.Exception != null || t.Result < 0 ? "Size unknown" : t.Result == 0 ? "Nothing downloaded yet" : SpeechTools.Size(t.Result) + " on your drive")));
        }

        // ---------------------------------------------------------------- About

        /// <summary>The free programs and models in this app. Name, what it does, whose it is, and its page.</summary>
        private static readonly string[][] Thanks =
        {
            new[] { "YTSubConverter", "makes the colored files for YouTube, by arcusmaximus", "https://github.com/arcusmaximus/YTSubConverter" },
            new[] { "Whisper", "writes down speech, by OpenAI, and by Const-me for the graphics card", "https://github.com/Const-me/Whisper" },
            new[] { "WhisperX", "finds the time of every word, by Max Bain", "https://github.com/m-bain/whisperX" },
            new[] { "MADLAD-400", "translates, by Google, made smaller by Nextcloud", "https://huggingface.co/google/madlad400-3b-mt" },
            new[] { "WeSpeaker", "tells people apart by their voices (CC BY 4.0)", "https://github.com/wenet-e2e/wespeaker" },
            new[] { "WebView2", "shows YouTube's own player, by Microsoft", "https://developer.microsoft.com/microsoft-edge/webview2" },
            new[] { "Hybrid Demucs", "turns the music down, by Meta", "https://github.com/facebookresearch/demucs" },
            new[] { "whisper.cpp", "checks the words, by Georgi Gerganov and others", "https://github.com/ggml-org/whisper.cpp" },
            new[] { "faster-whisper", "checks the words too, by SYSTRAN", "https://github.com/SYSTRAN/faster-whisper" },
            new[] { "CED", "hears sounds like door slams, by Heinrich Dinkel and others", "https://github.com/RicherMans/CED" },
            new[] { "FFmpeg", "opens many kinds of video and sound", "https://ffmpeg.org" }
        };

        private void FillAbout()
        {
            StackPanel p = Section("\uE946", "About");
            StackPanel head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 10) };
            using (Stream s = typeof(SettingsWindow).Assembly.GetManifestResourceStream("app.ico"))
                if (s != null)
                {
                    System.Windows.Media.Imaging.BitmapDecoder icon = System.Windows.Media.Imaging.BitmapDecoder.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    head.Children.Add(new Image { Source = icon.Frames.OrderByDescending(f => f.PixelWidth).First(), Width = 54, Height = 54, Margin = new Thickness(0, 0, 14, 0) });
                }
            StackPanel name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(new TextBlock { Text = Setup.AppName, FontSize = 19, FontWeight = FontWeights.SemiBold });
            name.Children.Add(Small("Version " + Setup.Version));
            head.Children.Add(name);
            p.Children.Add(head);
            p.Children.Add(new TextBlock { Text = "A subtitle editor for YouTube, with colors, glow and effects that show on the video itself. Everything runs on your own PC.", TextWrapping = TextWrapping.Wrap, LineHeight = 20 });
            Button tour = new Button { Content = "Show the tutorial", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            tour.SetResourceReference(StyleProperty, "Primary");
            tour.Click += delegate { Leave(Next.Tour); };
            Button bug = new Button { Content = "Report a bug", Margin = new Thickness(8, 12, 0, 0) };
            bug.Click += delegate { new BugWindow(false) { Owner = this }.ShowDialog(); };
            Button idea = new Button { Content = "I have an idea", Margin = new Thickness(8, 12, 0, 0) };
            idea.Click += delegate { new BugWindow(true) { Owner = this }.ShowDialog(); };
            StackPanel help = new StackPanel { Orientation = Orientation.Horizontal };
            help.Children.Add(tour);
            help.Children.Add(bug);
            help.Children.Add(idea);
            p.Children.Add(help);

            string[] news = Setup.News;
            if (news.Length > 0)
            {
                StackPanel n = Section("\uE735", "New in this version");
                foreach (string line in news) n.Children.Add(new TextBlock { Text = "\u2022 " + line, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 0, 0, 2) });
                Button pictures = new Button { Content = "Show it with pictures", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
                pictures.Click += delegate { new NewsWindow { Owner = this }.ShowDialog(); };
                n.Children.Add(pictures);
            }

            StackPanel t = Section("\uEB52", "Thanks to");
            t.Children.Add(Small("This app stands on free work of other people. Click a name to see its page."));
            foreach (string[] who in Thanks)
            {
                string page = who[2];
                TextBlock line = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 7, 0, 0) };
                System.Windows.Documents.Hyperlink link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(who[0])) { ToolTip = page, FontWeight = FontWeights.SemiBold };
                link.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Accent");
                link.Click += delegate { try { Process.Start(page); } catch (Exception ex) { Dialog.Show(this, "The page can't be opened", page + "\n\n" + ex.Message, "OK"); } };
                line.Inlines.Add(link);
                line.Inlines.Add(new System.Windows.Documents.Run(" " + who[1]));
                t.Children.Add(line);
            }
            StackPanel licenses = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            foreach (string whose in new[] { "YTSubConverter", "WebView2" })
            {
                string name2 = whose;
                Button license = new Button { Content = "License of " + name2, Margin = new Thickness(0, 0, 6, 0) };
                license.Click += delegate
                {
                    using (Stream s = typeof(SettingsWindow).Assembly.GetManifestResourceStream(name2 + "-LICENSE.txt"))
                    using (StreamReader r = new StreamReader(s)) Dialog.Show(this, "License of " + name2, System.Text.RegularExpressions.Regex.Replace(r.ReadToEnd().Replace("\r", ""), @"(?<!\n)\n(?!\n)", " "), "OK");
                };
                licenses.Children.Add(license);
            }
            t.Children.Add(licenses);
        }

        // ---------------------------------------------------------------- Building blocks

        private void Leave(Next next) { Then = next; Close(); }

        /// <summary>A list with the languages of the app, each one in its own words.</summary>
        internal static ComboBox LanguageBox()
        {
            ComboBox box = new ComboBox { Width = 150 };
            foreach (string[] l in Lang.All) box.Items.Add(new ComboBoxItem { Content = l[1], Tag = l[0] });
            box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == Lang.Code);
            AutomationProperties.SetName(box, "Language of the app");
            return box;
        }

        /// <summary>Remembers the language. Returns true when the app should start again right now to speak it.</summary>
        internal static bool ChooseLanguage(Window owner, string code)
        {
            if (code == Lang.Wanted) return false;
            AppSettings.Set("language", code);
            return code != Lang.Code && Dialog.Show(owner, "Another language", "The app speaks " + Lang.All.First(l => l[0] == code)[1] + " when it starts again.", "Start again now", "Later") == 0;
        }

        private StackPanel Section(string icon, string title)
        {
            StackPanel p = new StackPanel { Margin = new Thickness(16, 12, 16, 14) };
            StackPanel head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            TextBlock i = new TextBlock { Text = icon, FontSize = 16, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            i.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
            i.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            head.Children.Add(i);
            head.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold });
            p.Children.Add(head);
            Border card = new Border { Child = p, Margin = new Thickness(0, 0, 0, 10) };
            card.SetResourceReference(StyleProperty, "Card");
            _into.Children.Add(card);
            return p;
        }

        private static TextBlock Small(string text)
        {
            TextBlock t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            return t;
        }

        private static DockPanel Row(string label, string value, Control right)
        {
            DockPanel d = new DockPanel { Margin = new Thickness(0, 3, 0, 5) };
            right.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(right, right is ComboBox ? label : label + ": " + ((Button)right).Content);
            DockPanel.SetDock(right, Dock.Right);
            d.Children.Add(right);
            d.Children.Add(new TextBlock { Text = label, Width = value.Length > 0 ? 100 : 220, VerticalAlignment = VerticalAlignment.Center });
            TextBlock v = new TextBlock { Text = value, ToolTip = value.Length > 40 ? value : null, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 10, 0) };
            v.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            d.Children.Add(v);
            return d;
        }

        private CheckBox Tick(string text, bool on, Action<bool> change)
        {
            CheckBox c = new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 6, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
            c.Click += delegate
            {
                try { change(c.IsChecked == true); }
                catch (Exception ex) { c.IsChecked = c.IsChecked != true; Dialog.Show(this, "That didn't work", ex.Message, "OK"); }
            };
            return c;
        }
    }
}
