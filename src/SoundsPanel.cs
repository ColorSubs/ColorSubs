using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace YTColorSubtitles
{
    /// <summary>A window that asks something, works on it in the background and shows how far it is.</summary>
    public abstract class WorkWindow<T> : DarkWindow
    {
        protected readonly StackPanel Form = new StackPanel();
        protected readonly TextBlock Note = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 10, 0, 0) }, State = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
        /// <summary>What is heard right now.</summary>
        protected readonly LiveText Live = new LiveText();
        private readonly WorkTime _time = new WorkTime { Margin = new Thickness(0, 0, 0, 2) };
        /// <summary>The kind of work and how much of it there is, for a guess of the time. Both are set before the start.</summary>
        protected string Kind = "work";
        public double Length;
        public double Took { get { return _time.Seconds; } }
        private readonly ProgressBar _bar = new ProgressBar { Height = 8, Maximum = 100, BorderThickness = new Thickness(0), Margin = new Thickness(0, 12, 0, 8), Visibility = Visibility.Hidden };
        protected readonly Button StartButton = new Button { MinWidth = 96, IsDefault = true };
        private readonly Button _close = new Button { Content = "Close", MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        private SpeechJob _job;
        private bool _closeWhenDone;

        public T Result { get; private set; }
        public bool Done { get; private set; }

        protected WorkWindow(string title, double width)
        {
            Title = title;
            Width = width; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            StartButton.SetResourceReference(StyleProperty, "Primary");
            buttons.Children.Add(StartButton);
            buttons.Children.Add(_close);
            _bar.Background = Ui.Brush(Ui.Field);
            _bar.SetResourceReference(ForegroundProperty, "Accent");
            Note.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            StackPanel root = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
            foreach (UIElement e in new UIElement[] { Form, Note, _bar, _time, State, Live, buttons }) root.Children.Add(e);
            Content = root;
            StartButton.Click += delegate { Run(); };
            _close.Click += delegate { if (_job != null) Cancel(false); else Close(); };
            Closing += (o, e) => { if (_job != null) { e.Cancel = true; Cancel(true); } };
        }

        /// <summary>A choice with its name in front of it.</summary>
        protected static DockPanel Row(string label, ComboBox box)
        {
            DockPanel d = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            DockPanel.SetDock(box, Dock.Right);
            AutomationProperties.SetName(box, label);
            d.Children.Add(box);
            d.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            return d;
        }

        /// <summary>Returns the work with the choices of now, for a background thread. Null means that it can't start.</summary>
        protected abstract Func<SpeechJob, T> Prepare();
        /// <summary>Why this result is no reason to close the window, or null.</summary>
        protected virtual string Problem(T result) { return null; }

        /// <summary>Starts without a click.</summary>
        protected void Go() { Run(); }

        private void Run()
        {
            Func<SpeechJob, T> work = Prepare();
            if (work == null) return;
            SpeechJob job = _job = new SpeechJob();
            job.Progress = (percent, text) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_job != job || job.Cancelled) return;
                _bar.IsIndeterminate = percent < 0;
                if (percent >= 0) _bar.Value = percent;
                _time.Report(percent);
                State.Text = text;
            }));
            Live.Clear();
            job.Heard = text => Dispatcher.BeginInvoke(new Action(() => { if (_job == job && !job.Cancelled) Live.Add(text); }));
            Form.IsEnabled = StartButton.IsEnabled = false;
            _bar.Visibility = Visibility.Visible;
            _bar.Value = 0;
            State.Text = "Starting";
            _time.Start(Kind, Length);
            _close.Content = "Cancel";
            Task.Factory.StartNew(() => work(job), TaskCreationOptions.LongRunning).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => Finished(t))));
        }

        private void Cancel(bool close)
        {
            _closeWhenDone |= close;
            State.Text = "Stopping";
            _job.Cancel();
        }

        private void Finished(Task<T> t)
        {
            bool cancelled = _job.Cancelled;
            _job = null;
            Live.Clear();
            Form.IsEnabled = StartButton.IsEnabled = true;
            _bar.IsIndeterminate = false;
            _bar.Visibility = Visibility.Hidden;
            _close.Content = "Close";
            Exception ex = t.Exception == null ? null : t.Exception.GetBaseException();
            _time.Stop(ex == null && !cancelled);
            if (_closeWhenDone) { Close(); return; }
            if (!cancelled) Corner.Tell(ex == null ? Title + " is ready!" : Title + " stopped", ex == null ? "It took " + WorkClock.Clock(_time.Seconds) + "." : ex.Message);
            if (cancelled) { State.Text = "Stopped. Nothing was changed."; return; }
            if (ex != null) { State.Text = ex is SpeechException ? ex.Message : "It didn't work. " + ex.Message; return; }
            string problem = Problem(t.Result);
            if (problem != null) { State.Text = problem; return; }
            Result = t.Result;
            Done = true;
            try { DialogResult = true; }
            catch (InvalidOperationException) { Close(); }
        }
    }

    /// <summary>Listens to the video and finds its sounds.</summary>
    public class ListenWindow : WorkWindow<List<HeardSound>>
    {
        private static readonly double[] Least = { 0.5, 0.35, 0.22 };
        private readonly string _media;
        private readonly List<CheckBox> _groups = new List<CheckBox>();
        private readonly ComboBox _many = new ComboBox { Width = 210 }, _where = new ComboBox { Width = 210 };

        public bool AtTop { get { return _where.SelectedIndex == 0; } }

        public ListenWindow(string media) : base("Listen for sounds", 470)
        {
            _media = media;
            Kind = "sounds";
            Form.Children.Add(new TextBlock { Text = "Which sounds should it look for?", Margin = new Thickness(0, 0, 0, 6) });
            UniformGrid grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 10) };
            string off = AppSettings.Get("soundsoff", "");
            foreach (string g in SoundWords.Groups)
            {
                CheckBox c = new CheckBox { Content = g, IsChecked = !off.Split('|').Contains(g), Margin = new Thickness(0, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
                c.Click += delegate { Refresh(); };
                _groups.Add(c);
                grid.Children.Add(c);
            }
            Form.Children.Add(grid);
            foreach (string s in new[] { "Only clear sounds", "Normal", "As many as possible" }) _many.Items.Add(s);
            foreach (string s in new[] { "At the top of the video", "At the bottom" }) _where.Items.Add(s);
            _many.SelectedIndex = Math.Max(0, Math.Min(2, Util.ParseInt(AppSettings.Get("soundsmany", "1"), 1)));
            _where.SelectedIndex = AppSettings.Get("soundsplace", "top") == "top" ? 0 : 1;
            Form.Children.Add(Row("How many", _many));
            Form.Children.Add(Row("Where they are shown", _where));
            Refresh();
        }

        private void Refresh()
        {
            List<string> missing = SpeechJob.MissingForSounds();
            Note.Text = "It works on your own PC. Your subtitles stay, and the sounds come in between, like [door slams]." + (missing.Count > 0 ? " The first start downloads " + string.Join(" and ", missing) + "." : "") + " It can hear something wrong, so look through them.";
            StartButton.Content = missing.Count > 0 ? "Download and listen" : "Listen";
            StartButton.IsEnabled = _groups.Any(g => g.IsChecked == true);
        }

        protected override Func<SpeechJob, List<HeardSound>> Prepare()
        {
            List<string> on = _groups.Where(g => g.IsChecked == true).Select(g => (string)g.Content).ToList();
            AppSettings.Set("soundsoff", string.Join("|", SoundWords.Groups.Except(on)));
            AppSettings.Set("soundsmany", _many.SelectedIndex.ToString(Util.Inv));
            AppSettings.Set("soundsplace", AtTop ? "top" : "bottom");
            double least = Least[_many.SelectedIndex];
            return job => job.Listen(_media, SoundWords.All.Where(w => on.Contains(w.Group)), least);
        }

        protected override string Problem(List<HeardSound> result) { return result.Count == 0 ? "No sounds like that were found. You can try \"As many as possible\"." : null; }
    }

    /// <summary>The list of sound words to click, which opens above its button.</summary>
    public class SoundsPanel : Border
    {
        public event Action<string, bool> Picked;
        public event Action Listen;

        public SoundsPanel()
        {
            SetResourceReference(BackgroundProperty, "Panel");
            SetResourceReference(BorderBrushProperty, "Line");
            SetResourceReference(TextBlock.ForegroundProperty, "Text");
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(12);
            Padding = new Thickness(14, 12, 8, 12);
            Margin = new Thickness(0, 0, 0, 5);
            StackPanel all = new StackPanel { Width = 452 };
            Button listen = new Button { Margin = new Thickness(0, 0, 6, 8), ToolTip = "Finds door slams, laughs and other sounds in the whole video by itself" };
            listen.Content = "Listen to my video and add them all";
            listen.SetResourceReference(StyleProperty, "Primary");
            listen.Click += delegate { if (Listen != null) Listen(); };
            all.Children.Add(listen);
            TextBlock hint = new TextBlock { Text = "Or click one, to put it where the video is now:", Margin = new Thickness(1, 0, 0, 4) };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            all.Children.Add(hint);
            StackPanel list = new StackPanel();
            foreach (IGrouping<string, SoundWord> g in SoundWords.All.GroupBy(w => w.Group))
            {
                TextBlock title = new TextBlock { Text = g.Key, FontWeight = FontWeights.SemiBold, Margin = new Thickness(1, 7, 0, 5) };
                list.Children.Add(title);
                WrapPanel row = new WrapPanel();
                foreach (SoundWord w in g)
                {
                    SoundWord word = w;
                    // They don't take the focus, so the list stays open and another word can be tried.
                    Button b = new Button { Content = w.Text, Padding = new Thickness(8, 3, 8, 3), MinHeight = 24, Margin = new Thickness(0, 0, 4, 4), Focusable = false };
                    AutomationProperties.SetName(b, "Sound " + w.Text);
                    b.Click += delegate { if (Picked != null) Picked(word.Text, word.Lasts); };
                    row.Children.Add(b);
                }
                list.Children.Add(row);
            }
            all.Children.Add(new ScrollViewer { Content = list, MaxHeight = 290, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            DockPanel own = new DockPanel { Margin = new Thickness(0, 10, 6, 0) };
            Button add = new Button { Content = "Add", MinWidth = 60, Margin = new Thickness(6, 0, 0, 0) };
            TextBox text = new TextBox { MaxLength = 60, ToolTip = "Any other sound. The brackets come by themselves." };
            AutomationProperties.SetName(text, "Your own sound");
            AutomationProperties.SetName(add, "Add your own sound");
            TextBlock label = new TextBlock { Text = "Your own", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1, 0, 10, 0) };
            Action go = () => { if (SoundWords.InBrackets(text.Text).Length > 0 && Picked != null) { Picked(text.Text, false); text.Text = ""; } };
            add.Click += delegate { go(); };
            text.KeyDown += (o, e) => { if (e.Key == Key.Enter) { go(); e.Handled = true; } };
            DockPanel.SetDock(add, Dock.Right);
            DockPanel.SetDock(label, Dock.Left);
            own.Children.Add(add);
            own.Children.Add(label);
            own.Children.Add(text);
            all.Children.Add(own);
            Child = all;
        }
    }

    public partial class MainWindow
    {
        private readonly SoundsPanel _sounds = new SoundsPanel();
        /// <summary>The subtitle that was just made by a click on a word. Another click only changes its word.</summary>
        private SubLine _soundLine;

        private void WireSounds()
        {
            Popup list = Get<Popup>("SoundsPopup");
            Button open = Get<Button>("SoundsBtn");
            list.Child = _sounds;
            list.PlacementTarget = open;
            list.CustomPopupPlacementCallback = (size, target, offset) => new[] { new CustomPopupPlacement(new Point(target.Width - size.Width, -size.Height), PopupPrimaryAxis.Horizontal) };
            open.Click += delegate { _soundLine = null; list.IsOpen = true; };
            _sounds.PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape) { list.IsOpen = false; e.Handled = true; } };
            _sounds.Picked += AddSound;
            _sounds.Listen += delegate { list.IsOpen = false; ListenForSounds(); };
        }

        private void AddSound(string words, bool lasts)
        {
            bool top = AppSettings.Get("soundsplace", "top") == "top";
            string text = SoundWords.InBrackets(words);
            if (_soundLine != null && _doc.Lines.Contains(_soundLine) && Current == _soundLine)
            {
                _soundLine.Text = System.Text.RegularExpressions.Regex.Replace(_soundLine.Text, @"\[.*\]", m => text);
                LoadEditor();
            }
            else
            {
                Pause();
                _soundLine = SoundWords.Add(_doc, words, Round(_pos), lasts ? 3000 : 1500, top);
                SortLines();
                _doc.Renumber();
                Select(new[] { _soundLine });
                Timeline.Reveal(_soundLine);
            }
            Commit(null);
            Status(text + " is on the video now. Click another word to change it, or drag it on the timeline.");
        }

        private void ListenForSounds()
        {
            Pause();
            if (_mediaPath == null) { Dialog.Show(this, "No video yet", "Load your video first, and then the app can listen to it.", "OK"); return; }
            ListenWindow w = new ListenWindow(_mediaPath) { Owner = this, Length = _videoLength / 1000 };
            if (w.ShowDialog() == true) ApplySounds(w.Result, w.AtTop);
        }

        /// <summary>Puts the sounds that were heard between the other subtitles, as one undo step.</summary>
        public void ApplySounds(List<HeardSound> heard, bool top)
        {
            _restoring = true;
            if (OnlySampleLine) _doc.Lines.Clear();
            List<SubLine> added = SoundWords.AddAll(_doc, heard, top);
            _restoring = false;
            _doc.DropUnusedVariants();
            SortLines();
            _doc.Renumber();
            Select(added.Take(1));
            Commit(null);
            if (Current != null) ShowLine(Current);
            if (added.Count == 0) { Status("Every sound that was found is there already."); return; }
            string[] most = added.GroupBy(l => Util.StripTags(l.Text)).OrderByDescending(g => g.Count()).Take(4).Select(g => (g.Count() > 1 ? g.Count() + "x " : "") + g.Key).ToArray();
            Status("Added " + added.Count + (added.Count == 1 ? " sound: " : " sounds: ") + string.Join(", ", most) + (added.Select(l => l.Text).Distinct().Count() > 4 ? " and more" : "") + ". Look through them, and Ctrl+Z takes them all away.");
        }
    }
}
