using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace YTColorSubtitles
{
    /// <summary>Puts together what somebody needs to know to repair a mistake. It never sends anything, and private things are taken out.</summary>
    public static class BugReport
    {
        private const int LogLines = 90;

        /// <summary>Takes out where files are and what they are called, and the names of the user and the PC.</summary>
        public static string Clean(string text) { return Clean(text, Environment.UserName, Environment.MachineName); }

        internal static string Clean(string text, string user, string pc)
        {
            string s = text ?? "", root = SpeechTools.Root;
            // The files of the app itself say something about the mistake, and nothing about the user.
            s = Regex.Replace(s, Regex.Escape(root) + @"(?=[\\/""'\s]|$)", "%APP%", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"(?<![\w%])(?:[A-Za-z]:|\\\\[^\\/:*?""<>|\s]+)[\\/](?:[^\\/:*?""<>|\r\n]+[\\/])*([^\\/:*?""<>|\r\n]*)", m =>
            {
                // Behind a quote the sentence goes on, and it says what is wrong with the file.
                Match quoted = Regex.Match(m.Groups[1].Value, @"\.([A-Za-z0-9]{1,5})(?=['""])");
                if (quoted.Success) return "(a file)." + quoted.Groups[1].Value.ToLowerInvariant() + m.Groups[1].Value.Substring(quoted.Index + quoted.Length);
                Match ext = Regex.Match(m.Groups[1].Value, @"\.([A-Za-z0-9]{1,5})\b");
                return ext.Success ? "(a file)." + ext.Groups[1].Value.ToLowerInvariant() : "(a folder)";
            });
            s = Regex.Replace(s, @"https?://\S+", m => { Uri u; return Uri.TryCreate(m.Value.TrimEnd('.', ',', ')'), UriKind.Absolute, out u) ? u.Scheme + "://" + u.Host + "/..." : "(a link)"; });
            s = Regex.Replace(s, @"[\w.+-]+@[\w-]+\.[\w.]+", "(mail)");
            foreach (string name in new[] { user, pc }.Where(n => n != null && n.Length > 2)) s = Regex.Replace(s, @"(?<!\w)" + Regex.Escape(name) + @"(?!\w)", "(name)", RegexOptions.IgnoreCase);
            return s;
        }

        private static string Safe(Func<string> what)
        {
            try { return what() ?? "?"; }
            catch (Exception) { return "?"; }
        }

        private static string Windows()
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                int build = Util.ParseInt(k.GetValue("CurrentBuildNumber") as string ?? "", 0);
                return "Windows " + (build >= 22000 ? "11" : "10 or older") + " " + k.GetValue("DisplayVersion") + " (" + build + "), " + (Environment.Is64BitOperatingSystem ? "64" : "32") + " bit";
            }
        }

        private static string Graphics()
        {
            List<string> all = new List<string>();
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                foreach (string n in k.GetSubKeyNames().Where(n => Regex.IsMatch(n, @"^\d{4}$")))
                    using (RegistryKey c = k.OpenSubKey(n)) if (c.GetValue("DriverDesc") as string != null) all.Add((string)c.GetValue("DriverDesc"));
            return string.Join(", ", all.Distinct());
        }

        /// <summary>What is installed, because most problems with listening come from there.</summary>
        private static string Parts()
        {
            List<string> has = new List<string>();
            has.Add(SpeechTools.HasWhisperX ? "WhisperX is ready" : File.Exists(SpeechTools.Python) ? "WhisperX is there but not ready" : "no WhisperX");
            if (File.Exists(SpeechTools.Python)) has.Add(NewPc.IsOwn(NewPc.HomeOf(SpeechTools.WhisperXDir)) ? "own Python" : "Python of the PC");
            has.Add("models: " + string.Join(" ", SpeechTools.AllModels.Where(m => m.IsHere).Select(m => m.Name).DefaultIfEmpty("none")));
            has.Add(Team.HasCpp && Team.HasLarge ? "whisper team" : "no whisper team");
            has.Add(SpeechTools.FindOnPath("ffmpeg.exe") != null ? "ffmpeg" : "no ffmpeg");
            return string.Join(", ", has);
        }

        private static string LastLog()
        {
            if (!File.Exists(Log.FileName)) return "Nothing went wrong before.";
            List<string> lines = File.ReadAllLines(Log.FileName, Encoding.UTF8).ToList();
            return string.Join("\r\n", lines.Skip(Math.Max(0, lines.Count - LogLines)).Select(l => l.Length > 400 ? l.Substring(0, 400) + "..." : l));
        }

        public static string Idea(string what) { return "Idea for " + Setup.AppName + " " + Setup.Version + ":\r\n" + (string.IsNullOrWhiteSpace(what) ? "(nothing written)" : what.Trim()) + "\r\n"; }

        /// <param name="what">What the user wrote. That is left the way it is.</param>
        public static string Build(string what)
        {
            DriveInfo drive = new DriveInfo(Path.GetPathRoot(SpeechTools.Root));
            StringBuilder s = new StringBuilder();
            s.Append("What went wrong:\r\n").Append(string.IsNullOrWhiteSpace(what) ? "(nothing written)" : what.Trim()).Append("\r\n\r\n");
            s.Append("App: ").Append(Setup.Version).Append(Setup.RunsInstalled ? "" : ", not installed").Append("\r\n");
            s.Append("PC: ").Append(Safe(Windows)).Append(", ").Append(Environment.ProcessorCount).Append(" threads\r\n");
            s.Append("Graphics: ").Append(Safe(Graphics)).Append("\r\n");
            s.Append("Free space: ").Append(Safe(() => SpeechTools.Size(drive.AvailableFreeSpace))).Append("\r\n");
            s.Append("Parts: ").Append(Safe(Parts)).Append("\r\n\r\n");
            s.Append("The last things in the log:\r\n").Append(Clean(Safe(LastLog))).Append("\r\n");
            return s.ToString();
        }
    }

    /// <summary>For telling about a mistake. The report is shown before it goes anywhere, and the user passes it on.</summary>
    public class BugWindow : DarkWindow
    {
        private readonly TextBox _what = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 96, MaxLength = 4000, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly TextBox _all = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 170, FontSize = 12, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly TextBlock _state = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 20, Margin = new Thickness(0, 10, 0, 0) };

        public string Report { get { return _all.Text; } }

        private readonly TextBlock _note = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 8, 0, 0) };
        private readonly StackPanel _shown = new StackPanel { Visibility = Visibility.Collapsed };
        private readonly Image _image = new Image { Stretch = Stretch.Uniform, MaxHeight = 190, Cursor = Cursors.Hand, ToolTip = "Click it to see it big and to hide something" };
        private readonly DockPanel _add = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        private BitmapSource _picture;

        /// <summary>The picture that goes with the report, or null.</summary>
        public BitmapSource Picture
        {
            get { return _picture; }
            set
            {
                _picture = value;
                _image.Source = value;
                _shown.Visibility = value == null ? Visibility.Collapsed : Visibility.Visible;
                _add.Visibility = value == null ? Visibility.Visible : Visibility.Collapsed;
                // With a picture it isn't true anymore that the subtitles are not in it.
                _note.Text = "Nothing is sent by itself. " + (_idea ? "Copy it, and pass it on." : value == null ? "Your subtitles aren't in it, and the names of your files, your PC and you are taken out." : "The names of your files, your PC and you are taken out of the text.") + (Home.IsPublic ? " On GitHub everybody can read it, and you need a free account there." : "");
                // Both have to fit on a small screen.
                _all.Height = value != null || _idea ? 90 : 170;
            }
        }

        private readonly bool _idea;

        /// <param name="idea">A wish instead of a mistake. Then nothing about the PC is in it.</param>
        public BugWindow(bool idea)
        {
            _idea = idea;
            Title = idea ? "I have an idea" : "Report a bug";
            // The button for GitHub needs its room, in German most of all.
            Width = Home.IsPublic ? 660 : 540; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            StackPanel p = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
            p.Children.Add(new TextBlock { Text = idea ? "What should the app be able to do? What would you use it for?" : "What went wrong? What did you click right before it?", Margin = new Thickness(0, 0, 0, 6) });
            AutomationProperties.SetName(_what, idea ? "Your idea" : "What went wrong");
            p.Children.Add(_what);
            p.Children.Add(new TextBlock { Text = "This is the whole report", Margin = new Thickness(0, 12, 0, 6) });
            AutomationProperties.SetName(_all, "The whole report");
            p.Children.Add(_all);
            Pictures(p);
            _note.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            p.Children.Add(_note);
            Picture = null;
            p.Children.Add(_state);
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            Button copy = new Button { Content = idea ? "Copy my idea" : "Copy the report", MinWidth = 120 }, save = new Button { Content = "Save as a file", MinWidth = 100, Margin = new Thickness(8, 0, 0, 0) }, close = new Button { Content = "Close", MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            copy.SetResourceReference(StyleProperty, "Primary");
            Button send = new Button { Content = "Copy it and open GitHub", MinWidth = 120, Margin = new Thickness(0, 0, 8, 0), Visibility = Home.IsPublic ? Visibility.Visible : Visibility.Collapsed };
            if (Home.IsPublic) { send.SetResourceReference(StyleProperty, "Primary"); copy.ClearValue(StyleProperty); }
            foreach (Button b in new[] { send, copy, save, close }) buttons.Children.Add(b);
            p.Children.Add(buttons);
            Content = p;
            _what.TextChanged += delegate { Fill(); };
            copy.Click += delegate
            {
                // Another program can hold the clipboard.
                if (!AppPicture.Copy(_all.Text)) { _state.Text = NotCopied; return; }
                _state.Text = "Copied! Now you can paste it with Ctrl+V." + (_picture == null ? "" : Then);
            };
            // What somebody wrote only gets there when they paste it and press the button on that page.
            send.Click += delegate
            {
                if (!AppPicture.Copy(_all.Text)) { _state.Text = NotCopied; return; }
                _state.Text = "Copied! Paste it on the page that opens now with Ctrl+V." + (_picture == null ? "" : Then);
                MainWindow.Browse(Home.Report(idea));
            };
            save.Click += delegate
            {
                SaveFileDialog f = new SaveFileDialog { Title = Lang.T("Save the report"), Filter = "Text|*.txt", DefaultExt = ".txt", FileName = idea ? "Idea.txt" : "Bug report.txt", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) };
                if (f.ShowDialog(this) != true) return;
                try
                {
                    File.WriteAllText(f.FileName, _all.Text, new UTF8Encoding(true));
                    if (_picture != null) File.WriteAllBytes(Path.ChangeExtension(f.FileName, ".png"), AppPicture.Png(_picture));
                    _state.Text = _picture == null ? "Saved." : "Saved. The picture is next to it.";
                }
                catch (IOException ex) { _state.Text = "It couldn't be saved. " + ex.Message; }
                catch (UnauthorizedAccessException ex) { _state.Text = "It couldn't be saved. " + ex.Message; }
            };
            close.Click += delegate { Close(); };
            Loaded += delegate { _what.Focus(); };
            Fill();
        }

        private const string NotCopied = "Copying didn't work. Try again, or save it as a file.", Then = " After that, come back here, click \"Copy the picture\" and paste it there too.";

        /// <summary>The part for the picture: first the button, and after that the picture itself.</summary>
        private void Pictures(StackPanel p)
        {
            Button take = new Button { Content = "Add a picture of the app", MinWidth = 120 };
            TextBlock own = new TextBlock { Text = "Or paste your own picture with Ctrl+V.", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
            own.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            DockPanel.SetDock(take, Dock.Left);
            _add.Children.Add(take);
            _add.Children.Add(own);
            p.Children.Add(_add);

            AutomationProperties.SetName(_image, "The picture");
            _shown.Children.Add(new TextBlock { Text = "This is the picture. Everybody who gets it can see your subtitles and your video in it.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 6) });
            _shown.Children.Add(_image);
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            Button copy = new Button { Content = "Copy the picture" }, hide = new Button { Content = "Hide something", Margin = new Thickness(8, 0, 0, 0) }, gone = new Button { Content = "Remove", Margin = new Thickness(8, 0, 0, 0) };
            foreach (Button b in new[] { copy, hide, gone }) row.Children.Add(b);
            _shown.Children.Add(row);
            p.Children.Add(_shown);

            take.Click += delegate { Picture = AppPicture.Take(this); _state.Text = ""; };
            copy.Click += delegate { _state.Text = AppPicture.Copy(_picture) ? "The picture is copied! Now you can paste it with Ctrl+V." : NotCopied; };
            gone.Click += delegate { Picture = null; _state.Text = ""; };
            Action cover = () => { CoverWindow c = new CoverWindow(_picture) { Owner = this }; c.ShowDialog(); if (c.Result != null) Picture = c.Result; };
            hide.Click += delegate { cover(); };
            _image.MouseLeftButtonUp += delegate { cover(); };
            PreviewKeyDown += (o, e) =>
            {
                if (e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control) return;
                BitmapSource b = AppPicture.Pasted();
                if (b == null) return;
                e.Handled = true;
                Picture = b;
                _state.Text = "";
            };
        }

        private void Fill() { _all.Text = _idea ? BugReport.Idea(_what.Text) : BugReport.Build(_what.Text); }
    }
}

namespace YTColorSubtitles
{
    /// <summary>Gets a new PC ready, without listening to anything yet.</summary>
    public class SetupWindow : WorkWindow<bool>
    {
        public SetupWindow() : base("Getting ready", 440)
        {
            Kind = "setup";
            Form.Children.Add(new TextBlock { Text = "The app gets everything it needs. This happens only once, and nothing else on your PC is changed.", TextWrapping = TextWrapping.Wrap, LineHeight = 20 });
            Note.Visibility = Visibility.Collapsed;
            StartButton.Content = "Try again";
            Loaded += delegate { Go(); };
        }

        protected override Func<SpeechJob, bool> Prepare() { return job => job.SetUp(); }
    }
}
