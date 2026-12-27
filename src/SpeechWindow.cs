using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace YTColorSubtitles
{
    /// <summary>Asks how to turn speech into subtitles, runs it and shows how far it is.</summary>
    public class SpeechWindow : DarkWindow
    {
        // Not a constant, so the tests have choices of their own.
        public static string Settings = Path.Combine(SpeechTools.Root, "speech.txt");
        private static readonly int[] LineLengths = { 24, 42, 84 };

        private readonly List<SpokenSegment> _match;
        private readonly bool _canReplace;
        private readonly TextBlock _file = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _engineNote = Note(), _needs = Note(), _status = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
        private readonly ComboBox _task = new ComboBox(), _engine = new ComboBox(), _model = new ComboBox(), _language = new ComboBox(), _length = new ComboBox(), _effect = new ComboBox(), _look = new ComboBox(), _count = new ComboBox { Margin = new Thickness(0, 6, 0, 0) };
        private readonly CheckBox _people = new CheckBox { Content = "Give each person their own color", Margin = new Thickness(0, 6, 0, 2) };
        private readonly CheckBox _dash = new CheckBox { Content = "Put a - in front when another person starts talking", Margin = new Thickness(0, 6, 0, 2) };
        private readonly CheckBox _karaoke = new CheckBox { Content = "Light up each word as it is said", Margin = new Thickness(0, 6, 0, 2) };
        private readonly CheckBox _clean = new CheckBox { Content = "Turn the music down first, to hear the voices better", Margin = new Thickness(0, 6, 0, 2) };
        private readonly CheckBox _team = new CheckBox { Content = "Two more whispers check the words (a lot slower)", Margin = new Thickness(0, 6, 0, 2), ToolTip = "Where they heard something else, you can pick the right word." };
        private readonly CheckBox _replace = new CheckBox { Content = "Replace the lines I have now (Undo brings them back)", IsChecked = true };
        private readonly ProgressBar _bar = new ProgressBar { Height = 8, Maximum = 100, BorderThickness = new Thickness(0) };
        private readonly LiveText _live = new LiveText();
        private readonly WorkTime _time = new WorkTime { Margin = new Thickness(0, 0, 0, 2) };
        /// <summary>How long the video is, in seconds, or 0 when nobody knows. For a better guess of the time that is left.</summary>
        public double Length;
        private readonly Button _start = new Button { Content = "Start", MinWidth = 96, IsDefault = true }, _close = new Button { Content = "Close", MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        private readonly Button _pick = new Button { Content = "Choose file" };
        private readonly FrameworkElement _form, _karaokeRow, _karaokeLabel;
        // The three things this window can do. Every row says for which of them it is shown.
        private const int Write = 1, Time = 2, Paint = 4;
        private readonly List<KeyValuePair<FrameworkElement, int>> _rows = new List<KeyValuePair<FrameworkElement, int>>();
        private string _media, _length0;
        private SpeechJob _job;
        private bool _closeWhenDone, _filling;

        /// <summary>How many seconds the work took.</summary>
        public double Took { get { return _time.Seconds; } }
        public SpeechResult Result { get; private set; }
        public SpeechOptions Options { get; private set; }

        private static TextBlock Note() { return new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Ui.Brush(Ui.Dim), Margin = new Thickness(0, 5, 0, 0) }; }

        /// <param name="match">The user's own lines, offered for word timing. Empty when there are none.</param>
        public SpeechWindow(string media, List<SpokenSegment> match, bool canReplace)
        {
            _media = _length0 = media;
            _match = match;
            _canReplace = canReplace;
            Title = "Speech to text";
            Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            Grid form = new Grid();
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            form.ColumnDefinitions.Add(new ColumnDefinition());
            DockPanel file = new DockPanel();
            DockPanel.SetDock(_pick, Dock.Right);
            file.Children.Add(_pick);
            file.Children.Add(_file);
            AddRow(form, "Sound from", file, null, Write | Time | Paint);
            _task.Items.Add("Write subtitles from the speech");
            _task.Items.Add("Time the words of my subtitles to the voice");
            _task.Items.Add("Find out who is talking in my subtitles");
            AddRow(form, "What to do", _task, null, Write | Time | Paint);
            AddRow(form, "Music", _clean, null, Write | Time | Paint);
            _engine.Items.Add("Both (recommended)");
            _engine.Items.Add("WhisperX only");
            _engine.Items.Add("Const-me only");
            AddRow(form, "Engine", _engine, _engineNote, Write);
            AddRow(form, "Quality", _model, null, Write);
            AddRow(form, "Check", _team, null, Write);
            _team.IsChecked = AppSettings.Get("team", "") == "1";
            _team.Click += delegate { ShowState(); };
            AddRow(form, "Language", _language, null, Write | Time);
            _look.Items.Add("The style I use now");
            _look.Items.Add(CrewPreset.Name);
            AddRow(form, "Look", _look, null, Write);
            _count.Items.Add("Find out by itself how many people there are");
            for (int i = 2; i <= CrewPreset.People.Length; i++) _count.Items.Add(i + " people");
            AutomationProperties.SetName(_count, "How many people");
            StackPanel people = new StackPanel();
            people.Children.Add(_people);
            people.Children.Add(_dash);
            people.Children.Add(_count);
            AddRow(form, "People", people, null, Write | Paint);
            foreach (string s in new[] { "Short, about 4 words (good for karaoke)", "Normal, one row", "Long, two rows" }) _length.Items.Add(s);
            AddRow(form, "Line length", _length, null, Write);
            // The first effect is "No karaoke", and here the check box says that.
            foreach (string s in Ui.WordEffects.Skip(1)) _effect.Items.Add(s);
            StackPanel karaoke = new StackPanel();
            karaoke.Children.Add(_karaoke);
            karaoke.Children.Add(_effect);
            AutomationProperties.SetName(_effect, "Karaoke effect");
            AddRow(form, "Karaoke", karaoke, null, Write | Time | Paint);
            _karaokeLabel = _rows[_rows.Count - 2].Key;
            _karaokeRow = _rows[_rows.Count - 1].Key;
            AddRow(form, "", _replace, null, Write);
            _form = form;

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            _start.SetResourceReference(StyleProperty, "Primary");
            buttons.Children.Add(_start);
            buttons.Children.Add(_close);
            _bar.Background = Ui.Brush(Ui.Field);
            _bar.SetResourceReference(ForegroundProperty, "Accent");
            _bar.Visibility = Visibility.Hidden;
            _bar.Margin = new Thickness(0, 10, 0, 8);
            // On a small screen the choices scroll, and the buttons stay in sight.
            MaxHeight = SystemParameters.WorkArea.Height;
            StackPanel bottom = new StackPanel(), choices = new StackPanel();
            bottom.Children.Add(_bar);
            bottom.Children.Add(_time);
            bottom.Children.Add(_status);
            bottom.Children.Add(_live);
            bottom.Children.Add(buttons);
            choices.Children.Add(form);
            choices.Children.Add(_needs);
            DockPanel root = new DockPanel { Margin = new Thickness(20, 18, 20, 16) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);
            root.Children.Add(new ScrollViewer { Content = choices, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            Content = root;

            _filling = true;
            foreach (SpeechModel m in SpeechTools.AllModels) _model.Items.Add(new ComboBoxItem { Tag = m });
            _language.Items.Add(new ComboBoxItem { Content = "Find out by itself", Tag = "" });
            foreach (string l in SpeechTools.Languages) _language.Items.Add(new ComboBoxItem { Content = l.Substring(3) + (l[2] == '*' ? "" : " (no exact word times)"), Tag = l.Substring(0, 2) });
            Load();
            _task.IsEnabled = _match.Count > 0;
            _task.SelectedIndex = 0;
            _replace.Visibility = _canReplace ? Visibility.Visible : Visibility.Collapsed;
            _filling = false;

            foreach (ComboBox c in new[] { _task, _engine, _model, _language }) c.SelectionChanged += delegate { ShowState(); };
            _karaoke.Click += delegate
            {
                // Karaoke reads best in short lines, normal subtitles in whole rows. A choice of long lines stays.
                if (_karaoke.IsChecked == true && _length.SelectedIndex == 1) _length.SelectedIndex = 0;
                else if (_karaoke.IsChecked != true && _length.SelectedIndex == 0) _length.SelectedIndex = 1;
                ShowState();
            };
            _look.SelectionChanged += delegate
            {
                if (_filling) return;
                // The colors per person belong to this look.
                _people.IsChecked = _look.SelectedIndex == 1;
                if (_look.SelectedIndex != 1) { ShowState(); return; }
                // The preset comes with its own karaoke and short lines. Both can still be changed.
                _karaoke.IsChecked = true;
                _effect.SelectedIndex = (int)KaraokeMode.Highlight - 1;
                _length.SelectedIndex = 0;
                ShowState();
            };
            _dash.Click += delegate { ShowState(); };
            _clean.Click += delegate { ShowState(); };
            _people.Click += delegate
            {
                // Without this, ticking the box would also switch the karaoke of the look on.
                _filling = true;
                if (_people.IsChecked == true) _look.SelectedIndex = 1;
                _filling = false;
                ShowState();
            };
            _pick.Click += delegate
            {
                OpenFileDialog f = new OpenFileDialog { Title = Lang.T("Choose the video or sound"), Filter = MainWindow.MediaFilter };
                if (f.ShowDialog(this) == true) { _media = f.FileName; ShowState(); }
            };
            _start.Click += delegate { Run(); };
            _close.Click += delegate { if (_job != null) Cancel(false); else Close(); };
            Closing += (o, e) => { if (_job != null) { e.Cancel = true; Cancel(true); } };
            ShowState();
        }

        private void AddRow(Grid form, string label, FrameworkElement el, TextBlock note, int tasks)
        {
            int row = form.RowDefinitions.Count;
            form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock t = new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 0) };
            StackPanel p = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            p.Children.Add(el);
            if (note != null) p.Children.Add(note);
            if (label.Length > 0) AutomationProperties.SetName(el, label);
            Grid.SetRow(t, row);
            Grid.SetRow(p, row);
            Grid.SetColumn(p, 1);
            form.Children.Add(t);
            form.Children.Add(p);
            _rows.Add(new KeyValuePair<FrameworkElement, int>(t, tasks));
            _rows.Add(new KeyValuePair<FrameworkElement, int>(p, tasks));
        }

        private SpeechOptions Read()
        {
            return new SpeechOptions
            {
                Media = _media,
                Engine = (SpeechEngine)_engine.SelectedIndex,
                Model = (SpeechModel)((ComboBoxItem)_model.SelectedItem).Tag,
                Language = (string)((ComboBoxItem)_language.SelectedItem).Tag,
                Match = _task.SelectedIndex == 1 ? _match : null,
                Paint = _task.SelectedIndex == 2 ? _match : null,
                Colors = _people.IsChecked == true,
                Clean = _clean.IsChecked == true, Twice = _clean.IsChecked == true && _task.SelectedIndex == 0, Hints = MainWindow.Hints(),
                Team = _team.IsChecked == true && _task.SelectedIndex == 0 && _engine.SelectedIndex != (int)SpeechEngine.ConstMe,
                Dashes = _dash.IsChecked == true,
                People = _count.SelectedIndex > 0 ? _count.SelectedIndex + 1 : 0,
                MaxChars = LineLengths[_length.SelectedIndex],
                // Timing words is only useful for karaoke, so that task always has an effect.
                Effect = _task.SelectedIndex == 1 || _karaoke.IsChecked == true ? (KaraokeMode)(_effect.SelectedIndex + 1) : KaraokeMode.None,
                Crew = _task.SelectedIndex == 0 && _look.SelectedIndex == 1,
                Replace = !_canReplace || _replace.IsChecked == true
            };
        }

        private void ShowState()
        {
            if (_filling) return;
            SpeechOptions o = Read();
            bool matching = o.Match != null;
            _file.Text = _media == null ? "Choose a video or sound file" : Path.GetFileName(_media);
            _file.ToolTip = _media;
            bool painting = o.Paint != null;
            int task = painting ? Paint : matching ? Time : Write;
            foreach (KeyValuePair<FrameworkElement, int> e in _rows) e.Key.Visibility = (e.Value & task) != 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!_canReplace) _replace.Visibility = Visibility.Collapsed;
            _count.Visibility = o.Colors || o.Dashes ? Visibility.Visible : Visibility.Collapsed;
            // Without colors, this task leaves the look of the lines alone.
            if (painting && !o.Colors)
                foreach (KeyValuePair<FrameworkElement, int> e in _rows)
                    if (e.Key == _karaokeRow || e.Key == _karaokeLabel) e.Key.Visibility = Visibility.Collapsed;
            _team.IsEnabled = o.Engine != SpeechEngine.ConstMe;
            _karaoke.Visibility = matching ? Visibility.Collapsed : Visibility.Visible;
            _effect.Visibility = o.Effect != KaraokeMode.None ? Visibility.Visible : Visibility.Collapsed;
            _effect.Margin = new Thickness(0, matching ? 0 : 6, 0, 0);
            foreach (ComboBoxItem i in _model.Items)
            {
                SpeechModel m = (SpeechModel)i.Tag;
                bool here = o.Engine == SpeechEngine.WhisperX ? Directory.Exists(Path.Combine(SpeechTools.Models, "models--Systran--faster-whisper-" + m.Name)) : m.IsHere;
                i.Content = m.Label + " (" + m.Name + (here ? ", ready)" : ", downloads " + SpeechTools.Size(m.Bytes) + " once)");
            }
            _engineNote.Text = o.Engine == SpeechEngine.Both ? "Const-me's Whisper writes the words on your graphics card. WhisperX finds when each word is said."
                : o.Engine == SpeechEngine.WhisperX ? "WhisperX does everything on the processor. Slower, but it can be better at skipping silence and music."
                : "Fastest, and needs no Python. Word times are only estimated, so karaoke won't follow the voice exactly.";
            bool pickLanguage = !matching && !painting && o.Engine == SpeechEngine.ConstMe && o.Language.Length == 0;
            List<string> missing = SpeechTools.Missing(o);
            _needs.Text = pickLanguage ? "Pick the language. Const-me's Whisper can't find it out by itself."
                : missing.Count > 0 ? "The first start downloads " + string.Join(" and ", missing) + "." : "";
            // The language decides the size of this download, so say it before a big one starts by itself.
            if (!pickLanguage && !painting && o.Language.Length == 0 && (matching || o.Engine != SpeechEngine.ConstMe))
                _needs.Text = (_needs.Text + " A language you use for the first time also downloads its word timing model: 0.4 GB for English, French, German, Spanish and Italian, 3.9 GB for Norwegian, about 1.3 GB for others.").Trim();
            _needs.Visibility = _needs.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _start.IsEnabled = _job == null && _media != null && !pickLanguage && (!painting || o.Colors || o.Dashes);
            _start.Content = missing.Count > 0 && !pickLanguage ? "Download and start" : "Start";
        }

        private void Run()
        {
            Options = Read();
            Save();
            AppSettings.Set("team", _team.IsChecked == true ? "1" : "");
            SpeechJob job = _job = new SpeechJob();
            job.Progress = (percent, text) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_job != job || job.Cancelled) return;
                _bar.IsIndeterminate = percent < 0;
                if (percent >= 0) _bar.Value = percent;
                _time.Report(percent);
                _status.Text = text;
            }));
            _live.Clear();
            job.Heard = text => Dispatcher.BeginInvoke(new Action(() => { if (_job == job && !job.Cancelled) _live.Add(text); }));
            _form.IsEnabled = false;
            _bar.Visibility = Visibility.Visible;
            _bar.Value = 0;
            _status.Text = "Starting";
            _time.Start("speech" + _task.SelectedIndex + _engine.SelectedIndex + _model.SelectedIndex + (Options.Colors || Options.Dashes ? "p" : "") + (Options.Clean ? "c" : "") + (Options.Team ? "t" : ""), _length0 == _media ? Length : 0);
            _close.Content = "Cancel";
            ShowState();
            Task.Factory.StartNew(() => job.Run(Options), TaskCreationOptions.LongRunning).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => Finished(t))));
        }

        private void Cancel(bool close)
        {
            _closeWhenDone |= close;
            _status.Text = "Stopping";
            _job.Cancel();
        }

        private void Finished(Task<SpeechResult> t)
        {
            bool cancelled = _job.Cancelled;
            _job = null;
            _live.Clear();
            _form.IsEnabled = true;
            _bar.IsIndeterminate = false;
            _bar.Visibility = Visibility.Hidden;
            _close.Content = "Close";
            Exception ex = t.Exception == null ? null : t.Exception.GetBaseException();
            _time.Stop(ex == null && !cancelled);
            if (_closeWhenDone) { Close(); return; }
            if (!cancelled) Corner.Tell(ex == null ? "Your subtitles are ready!" : "Speech to text stopped", ex == null ? "It took " + WorkClock.Clock(_time.Seconds) + "." : ex.Message);
            ShowState();
            if (cancelled) { _status.Text = "Stopped. Nothing was changed."; return; }
            if (ex != null) { _status.Text = ex is SpeechException ? ex.Message : "It didn't work. " + ex.Message; return; }
            if (t.Result.Segments.Count == 0) { _status.Text = "No speech was found in this file."; return; }
            Result = t.Result;
            try { DialogResult = true; }
            catch (InvalidOperationException) { Close(); }
        }

        // ---------------------------------------------------------------- Remembering the choices

        private void Load()
        {
            Dictionary<string, string> v = new Dictionary<string, string>();
            try
            {
                if (File.Exists(Settings))
                    foreach (string[] p in File.ReadAllLines(Settings).Select(l => l.Split('=')).Where(p => p.Length == 2)) v[p[0]] = p[1];
            }
            catch (IOException) { }
            Func<string, int, int, int> number = (key, max, fallback) => { string s; int n; return v.TryGetValue(key, out s) && int.TryParse(s, out n) && n >= 0 && n < max ? n : fallback; };
            // Without saved choices, use the best model that is already here.
            int model = Array.FindLastIndex(SpeechTools.AllModels, m => m.IsHere);
            _engine.SelectedIndex = number("engine", 3, 0);
            _model.SelectedIndex = number("model", SpeechTools.AllModels.Length, model < 0 ? 1 : model);
            // Normal subtitles unless karaoke was asked for. The line length was saved together with that choice.
            _karaoke.IsChecked = number("karaoke", 2, 0) == 1;
            _look.SelectedIndex = number("dream", 2, 0);
            _people.IsChecked = number("people", 2, _look.SelectedIndex) == 1;
            _count.SelectedIndex = number("count", _count.Items.Count, 0);
            // It needs WhisperX, so it doesn't start a big download on a PC that doesn't have that yet.
            _dash.IsChecked = number("dash", 2, SpeechTools.HasWhisperX ? 1 : 0) == 1;
            // Nobody who has the model already has to look for this first.
            _clean.IsChecked = number("clean", 2, SpeechTools.HasSeparator ? 1 : 0) == 1;
            _length.SelectedIndex = v.ContainsKey("karaoke") ? number("length", LineLengths.Length, 1) : 1;
            _effect.SelectedIndex = Math.Max(0, number("effect", Ui.WordEffects.Length, (int)KaraokeMode.CurrentWord) - 1);
            string language;
            v.TryGetValue("language", out language);
            _language.SelectedItem = _language.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == language) ?? _language.Items[0];
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(SpeechTools.Root);
                File.WriteAllLines(Settings, new[]
                {
                    "engine=" + _engine.SelectedIndex, "model=" + _model.SelectedIndex, "length=" + _length.SelectedIndex,
                    "dream=" + _look.SelectedIndex, "people=" + (_people.IsChecked == true ? 1 : 0), "count=" + _count.SelectedIndex, "dash=" + (_dash.IsChecked == true ? 1 : 0), "clean=" + (_clean.IsChecked == true ? 1 : 0), "karaoke=" + (_karaoke.IsChecked == true ? 1 : 0), "effect=" + (_effect.SelectedIndex + 1),
                    "language=" + (string)((ComboBoxItem)_language.SelectedItem).Tag
                });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
