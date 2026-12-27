using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace YTColorSubtitles
{
    /// <summary>
    /// The panel for talking over a video: a button to record, the words that come next like on a teleprompter, and what to do with the recording.
    /// </summary>
    public class VoicePanel : DockPanel
    {
        public static readonly Color Red = Ui.Hex("#F0354B");

        public readonly Button Record = new Button { Width = 74, Height = 74, Padding = new Thickness(0), ToolTip = "Record or stop (R)" };
        public readonly Button Close = new Button { Content = "\uE711", Width = 30, Height = 28, Padding = new Thickness(0), ToolTip = "Close" }, Delete = new Button { Content = "Delete recording", ToolTip = "Deletes the recording at this place of the video" };
        public readonly Button SaveSound = new Button { Content = "Save my voice", ToolTip = "A sound file with only your voice, as long as the video. YouTube can use it as another language." }, SaveVideo = new Button { Content = "Save the video", ToolTip = "The video with your voice in it" };
        public readonly ComboBox Mic = new ComboBox(), Sound = new ComboBox();
        public readonly CheckBox Clear = new CheckBox { Content = "Make my voice clearer", ToolTip = "Less noise, and always equally loud" }, Phones = new CheckBox { Content = "I wear headphones", ToolTip = "Then you hear the video while you talk. Without headphones it would be in your recording." }, One = new CheckBox { Content = "Only the chosen subtitle", ToolTip = "Records one subtitle again. It starts a moment before it, and stops by itself." };
        public readonly TextBlock State = new TextBlock { FontSize = 12.5 }, Time = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 15, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        public readonly TextBlock Say = new TextBlock { Own = true, FontSize = 27, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxHeight = 118, TextTrimming = TextTrimming.CharacterEllipsis };
        public readonly TextBlock Next = new TextBlock { Own = true, FontSize = 15, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        private readonly Rectangle _left = new Rectangle { Height = 4, RadiusX = 2, RadiusY = 2, HorizontalAlignment = HorizontalAlignment.Left }, _level = new Rectangle { Height = 6, RadiusX = 3, RadiusY = 3, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Border _leftBack = new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(40, 14, 40, 0) }, _levelBack = new Border { Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 8, 0, 0) };
        private readonly Ellipse _ring = new Ellipse { StrokeThickness = 3, Width = 72, Height = 72 };
        private readonly Border _dot = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20) };

        public VoicePanel()
        {
            LastChildFill = true;
            // The button and the microphone.
            StackPanel left = new StackPanel { Width = 214, Margin = new Thickness(16, 12, 0, 12), VerticalAlignment = VerticalAlignment.Center };
            Grid face = new Grid();
            _dot.Background = new SolidColorBrush(Red);
            _ring.Stroke = new SolidColorBrush(Color.FromArgb(150, Red.R, Red.G, Red.B));
            face.Children.Add(_ring);
            face.Children.Add(_dot);
            Record.Content = face;
            Record.Background = Brushes.Transparent;
            Record.BorderThickness = new Thickness(0);
            Record.HorizontalAlignment = HorizontalAlignment.Center;
            AutomationProperties.SetName(Record, "Record");
            Time.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            left.Children.Add(Record);
            left.Children.Add(Time);
            AutomationProperties.SetName(Mic, "Microphone");
            Mic.Margin = new Thickness(0, 8, 0, 0);
            left.Children.Add(Mic);
            _levelBack.SetResourceReference(Border.BackgroundProperty, "Field");
            _levelBack.Child = _level;
            left.Children.Add(_levelBack);
            DockPanel.SetDock(left, Dock.Left);
            Children.Add(left);

            // What happens with it.
            StackPanel right = new StackPanel { Width = 232, Margin = new Thickness(0, 10, 14, 12) };
            Close.SetResourceReference(StyleProperty, "Flat");
            Close.SetResourceReference(Control.FontFamilyProperty, "Icons");
            Close.HorizontalAlignment = HorizontalAlignment.Right;
            AutomationProperties.SetName(Close, "Close voiceover");
            DockPanel head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(Close, Dock.Right);
            head.Children.Add(Close);
            head.Children.Add(new TextBlock { Text = "The sound of the video", VerticalAlignment = VerticalAlignment.Center });
            right.Children.Add(head);
            foreach (string s in new[] { "Off", "Quieter while I talk", "Normal" }) Sound.Items.Add(s);
            AutomationProperties.SetName(Sound, "The sound of the video");
            right.Children.Add(Sound);
            foreach (CheckBox c in new[] { Clear, Phones, One }) { c.Margin = new Thickness(0, 7, 0, 0); c.HorizontalAlignment = HorizontalAlignment.Left; right.Children.Add(c); }
            Grid save = new Grid { Margin = new Thickness(0, 11, 0, 0) };
            save.ColumnDefinitions.Add(new ColumnDefinition()); save.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) }); save.ColumnDefinitions.Add(new ColumnDefinition());
            SaveVideo.SetResourceReference(StyleProperty, "Primary");
            SaveSound.Padding = SaveVideo.Padding = new Thickness(6, 4, 6, 4);
            Grid.SetColumn(SaveVideo, 2);
            save.Children.Add(SaveSound);
            save.Children.Add(SaveVideo);
            right.Children.Add(save);
            Delete.SetResourceReference(StyleProperty, "Flat");
            Delete.Margin = new Thickness(0, 4, 0, 0);
            Delete.HorizontalAlignment = HorizontalAlignment.Stretch;
            right.Children.Add(Delete);
            DockPanel.SetDock(right, Dock.Right);
            Children.Add(right);

            // The teleprompter.
            StackPanel middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 8, 18, 8) };
            State.TextAlignment = TextAlignment.Center;
            State.TextWrapping = TextWrapping.Wrap;
            State.Margin = new Thickness(0, 0, 0, 8);
            State.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            Next.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            middle.Children.Add(State);
            middle.Children.Add(Say);
            _leftBack.SetResourceReference(Border.BackgroundProperty, "Field");
            _leftBack.Child = _left;
            middle.Children.Add(_leftBack);
            middle.Children.Add(Next);
            Children.Add(middle);
            Part(0, Red);
        }

        /// <summary>The bar under the words: how much of them is over already.</summary>
        public void Part(double part, Color color)
        {
            _left.Width = Math.Max(0, Math.Min(1, part)) * _leftBack.ActualWidth;
            _left.Fill = Ui.Brush(color);
        }

        public void Level(double level)
        {
            double show = level <= 0.001 ? 0 : Math.Max(0, Math.Min(1, 1 + 20 * Math.Log10(level) / 48));
            _level.Width = show * _levelBack.ActualWidth;
            _level.Fill = Ui.Brush(level > 0.96 ? Red : show > 0.85 ? Ui.Hex("#FFC72E") : Ui.Hex("#4FD07A"));
        }

        private bool _on;
        /// <summary>A circle means record, a square means stop.</summary>
        public void Recording(bool on)
        {
            if (_on == on) return;
            _on = on;
            _dot.Width = _dot.Height = on ? 28 : 40;
            _dot.CornerRadius = new CornerRadius(on ? 6 : 20);
            _ring.Fill = on ? new SolidColorBrush(Color.FromArgb(46, Red.R, Red.G, Red.B)) : null;
            AutomationProperties.SetName(Record, on ? "Stop" : "Record");
            foreach (UIElement e in new UIElement[] { Mic, Sound, Clear, Phones, One, SaveSound, SaveVideo, Delete }) e.IsEnabled = !on;
        }
    }

    /// <summary>Saves the voice or the video, and shows how far it is.</summary>
    public class VoiceSaveWindow : WorkWindow<string>
    {
        private readonly Func<SpeechJob, string> _work;

        public VoiceSaveWindow(string about, Func<SpeechJob, string> work) : base("Voiceover", 460)
        {
            _work = work;
            Kind = "voiceover";
            Note.Text = about;
            StartButton.Content = "Save";
            Loaded += delegate { Go(); };
        }

        protected override Func<SpeechJob, string> Prepare() { return _work; }
    }

    // The button "Voiceover": talk over the video yourself.
    public partial class MainWindow
    {
        private enum Talk { No, Counts, Records }

        private VoicePanel _panel;
        private VoiceTakes _takes = new VoiceTakes();
        private MicIn _mic;
        private VoiceOut _voice;
        private Talk _talk;
        private string _takesOf;
        private bool _leading;
        private double _recordFrom, _keepFrom, _keepTo;
        private DateTime _countsUntil;
        private readonly List<double> _shifts = new List<double>();
        private DispatcherTimer _voiceTimer;
        /// <summary>For tests, which don't want to wait: how long it counts down, in seconds.</summary>
        public static double CountDown = 3;

        private bool IsTalking { get { return _panel != null && Get<Border>("VoiceCard").Visibility == Visibility.Visible; } }

        private void WireVoice()
        {
            Get<Button>("VoiceBtn").Click += delegate { ShowVoice(!IsTalking); };
            Closed += delegate { StopMic(); StopVoice(); };
        }

        /// <summary>Not a constant, so the tests have a folder of their own.</summary>
        public static string VoiceRoot = Path.Combine(SpeechTools.Root, "voiceover");
        private string VoiceFolder { get { return Path.Combine(VoiceRoot, MediaCopy.NameFor(_mediaPath)); } }

        private void ShowVoice(bool on)
        {
            if (!on)
            {
                if (_panel == null) return;
                if (_talk != Talk.No) StopTalking();
                _voiceTimer.Stop();
                StopMic();
                StopVoice();
                Get<Border>("VoiceCard").Visibility = Visibility.Collapsed;
                Get<FrameworkElement>("Editor").Visibility = Visibility.Visible;
                Timeline.Voice = null;
                if (_hasVideo) { Media.Volume = 0.5; Media.IsMuted = false; }
                return;
            }
            Pause();
            if (_mediaPath == null || !_hasVideo)
            {
                Status(_link != null ? "Voiceover needs the video as a file. It can't put your voice into a YouTube link." : "Load a video first. Then you can talk over it.");
                return;
            }
            if (_panel == null) MakeVoicePanel();
            _voiceNote = null;
            if (_takesOf != _mediaPath)
            {
                try { _takes = VoiceTakes.Load(VoiceFolder); }
                catch (IOException) { _takes = new VoiceTakes(); }
                _takesOf = _mediaPath;
            }
            // The panel takes the place of the editor, so it has to be as high as that.
            Get<FrameworkElement>("Editor").Visibility = Visibility.Hidden;
            Get<Border>("VoiceCard").Visibility = Visibility.Visible;
            _panel.Mic.Items.Clear();
            _panel.Mic.Items.Add("Normal microphone");
            foreach (string s in MicIn.Names()) _panel.Mic.Items.Add(new ComboBoxItem { Content = new TextBlock { Own = true, Text = s } });
            string known = AppSettings.Get("mic", "");
            _panel.Mic.SelectedItem = _panel.Mic.Items.OfType<ComboBoxItem>().FirstOrDefault(i => ((TextBlock)i.Content).Text == known) ?? _panel.Mic.Items[0];
            _panel.SaveVideo.Content = Media.HasVideo ? "Save the video" : "Save the song";
            ShowTakes();
            StartMic();
            _voiceTimer.Start();
            VoiceTime(_pos);
            _panel.Record.Focus();
        }

        private void MakeVoicePanel()
        {
            VoicePanel p = _panel = new VoicePanel();
            Get<Border>("VoiceCard").Child = p;
            p.Sound.SelectedIndex = Math.Max(0, Math.Min(2, Util.ParseInt(AppSettings.Get("voicesound", "1"), 1)));
            p.Clear.IsChecked = AppSettings.Get("voiceclear", "1") == "1";
            p.Phones.IsChecked = AppSettings.Get("voicephones", "0") == "1";
            p.Sound.SelectionChanged += delegate { AppSettings.Set("voicesound", p.Sound.SelectedIndex.ToString(Util.Inv)); };
            p.Clear.Click += delegate { AppSettings.Set("voiceclear", p.Clear.IsChecked == true ? "1" : "0"); };
            p.Phones.Click += delegate { AppSettings.Set("voicephones", p.Phones.IsChecked == true ? "1" : "0"); };
            p.Mic.SelectionChanged += delegate
            {
                ComboBoxItem i = p.Mic.SelectedItem as ComboBoxItem;
                if (p.Mic.SelectedIndex < 0 || !IsTalking) return;
                AppSettings.Set("mic", i == null ? "" : ((TextBlock)i.Content).Text);
                StartMic();
            };
            p.Record.Click += delegate { if (_talk == Talk.No) StartTalking(); else StopTalking(); };
            p.Close.Click += delegate { ShowVoice(false); };
            p.Delete.Click += delegate { DeleteTake(); };
            p.SaveSound.Click += delegate { SaveVoice(false); };
            p.SaveVideo.Click += delegate { SaveVoice(true); };
            _voiceTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
            _voiceTimer.Tick += delegate { VoiceTick(); };
        }

        private bool StartMic()
        {
            StopMic();
            try { _mic = new MicIn(_panel.Mic.SelectedIndex - 1); return true; }
            catch (InvalidOperationException ex) { VoiceSays(ex.Message); return false; }
        }

        private void StopMic() { if (_mic != null) _mic.Dispose(); _mic = null; }
        private void StopVoice() { if (_voice != null) _voice.Dispose(); _voice = null; }

        private string _voiceNote;
        /// <summary>Something that went wrong, shown until the next recording.</summary>
        private void VoiceSays(string text) { _voiceNote = text; if (_panel != null) _panel.State.Text = text; }

        private void ShowTakes()
        {
            Timeline.Voice = _takes.All.Select(t => new Point(t.Start, t.End)).ToList();
            bool any = _takes.All.Count > 0;
            _panel.SaveSound.IsEnabled = _panel.SaveVideo.IsEnabled = any;
            _panel.Delete.Visibility = any ? Visibility.Visible : Visibility.Hidden;
        }

        // ---------------------------------------------------------------- Recording

        private void StartTalking()
        {
            Pause();
            _voiceNote = null;
            if (_mic == null && !StartMic()) return;
            SubLine one = _panel.One.IsChecked == true ? Current : null;
            _keepFrom = one == null ? 0 : Math.Max(0, one.Start - 250);
            _keepTo = one == null ? double.MaxValue : one.End + 500;
            _leading = true;
            if (one != null) Seek(Math.Max(0, one.Start - 1500));
            else if (_pos >= Timeline.Length - 300) Seek(0);
            else
            {
                // A click on a subtitle puts the video a little after its start. Then the first word would be missing.
                SubLine at = Spoken().FirstOrDefault(l => l.Start < _pos && _pos < l.End && _pos - l.Start < 1500);
                if (at != null) { _keepFrom = Math.Max(0, at.Start - 250); Seek(Math.Max(0, at.Start - 1000)); }
            }
            _leading = false;
            _recordFrom = _pos;
            _talk = Talk.Counts;
            _countsUntil = DateTime.UtcNow.AddSeconds(CountDown);
            _panel.Recording(true);
            VoiceTick();
        }

        private void BeginTake()
        {
            _talk = Talk.Records;
            _shifts.Clear();
            _leading = true;
            // Without headphones the microphone would hear the video too.
            Media.IsMuted = _panel.Phones.IsChecked != true;
            Media.Volume = 0.5;
            _mic.Begin();
            Play(_keepTo < double.MaxValue ? Math.Min(_keepTo + 100, Timeline.Length - 60) : -1);
            _leading = false;
        }

        private void StopTalking()
        {
            Talk was = _talk;
            _talk = Talk.No;
            _panel.Recording(false);
            if (was == Talk.Records)
            {
                short[] sound = _mic == null ? new short[0] : _mic.End();
                Pause();
                // The video and the microphone don't start at exactly the same moment. The middle of many looks at both says how far they are apart.
                double shift = _shifts.Count == 0 ? _recordFrom : _shifts.OrderBy(x => x).ElementAt(_shifts.Count / 2);
                VoiceTake take = Cut(new VoiceTake { Start = shift, Sound = sound }, Math.Max(_recordFrom, _keepFrom), _keepTo);
                take.Start = Math.Max(0, take.Start);
                if (take.Sound.Length < VoiceSound.Rate / 5) VoiceSays("That was too short.");
                else if (VoiceSound.Peak(take.Sound) < 0.0012) VoiceSays("Nothing was heard. Is this the right microphone, and is it switched on? In the Windows settings under Privacy, Microphone, apps must be allowed to use it.");
                else
                {
                    _takes.Add(take);
                    KeepTakes();
                    ShowTakes();
                    // Back to the start, so one click on play lets you hear it.
                    Seek(take.Start);
                    VoiceSays("Recorded! Press play to hear it with the video.");
                }
            }
            if (_hasVideo) Media.IsMuted = false;
            ShowTakes();
            VoiceTime(_pos);
        }

        internal static VoiceTake Cut(VoiceTake t, double from, double to)
        {
            int a = (int)Math.Max(0, (from - t.Start) * VoiceSound.Rate / 1000), b = (int)Math.Min(t.Sound.Length, Math.Max(0, (to - t.Start) * VoiceSound.Rate / 1000));
            if (a == 0 && b == t.Sound.Length) return t;
            return new VoiceTake { Start = t.Start + a * 1000.0 / VoiceSound.Rate, Sound = b <= a ? new short[0] : t.Sound.Skip(a).Take(b - a).ToArray() };
        }

        private void KeepTakes()
        {
            try { _takes.Save(VoiceFolder); }
            catch (IOException ex) { VoiceSays("The recording can't be kept: " + ex.Message); }
            catch (UnauthorizedAccessException ex) { VoiceSays("The recording can't be kept: " + ex.Message); }
        }

        private void DeleteTake()
        {
            VoiceTake t = _takes.Find(_pos) ?? _takes.All.OrderBy(x => Math.Min(Math.Abs(x.Start - _pos), Math.Abs(x.End - _pos))).FirstOrDefault();
            if (t == null) return;
            if (Dialog.Show(this, "Delete this recording?", "It starts at " + Util.Time((long)t.Start) + " and is " + Math.Max(1, (int)Math.Round((t.End - t.Start) / 1000)) + " seconds long. It can't be brought back.", "Delete", "Keep it") != 0) return;
            _takes.All.Remove(t);
            KeepTakes();
            ShowTakes();
            VoiceSays("Deleted.");
        }

        // ---------------------------------------------------------------- While it plays

        /// <summary>The video starts to play.</summary>
        private void VoicePlays()
        {
            if (!IsTalking || _talk == Talk.Records) return;
            StopVoice();
            if (_takes.All.Count > 0)
            {
                bool clear = _panel.Clear.IsChecked == true;
                VoiceTakes takes = _takes;
                // Cleaning takes a moment the first time, so do it before the sound has to be there.
                if (clear) foreach (VoiceTake t in takes.All) { short[] c = t.Clear; }
                _voice = new VoiceOut(_pos, (to, at) => takes.Mix(to, at, clear));
            }
        }

        /// <summary>The video stops, or somebody jumps to another place while it is recorded.</summary>
        private void VoiceStops()
        {
            StopVoice();
            if (_talk == Talk.Records && !_leading) StopTalking();
        }

        /// <summary>Every picture while the video plays.</summary>
        private void VoiceFrame(double t)
        {
            if (!IsTalking) return;
            if (_talk == Talk.Records)
            {
                // The player needs a moment until it really runs.
                if (_mic != null && t > _recordFrom + 150 && _shifts.Count < 4000) _shifts.Add(t - _mic.Recorded);
            }
            else
            {
                if (_voice != null) _voice.Sync(t);
                int kind = _panel.Sound.SelectedIndex;
                Media.IsMuted = kind == 0 && _takes.All.Count > 0;
                double want = kind == 1 && _takes.Talks(t, 220) ? 0.5 * VoiceSound.Quiet : 0.5;
                Media.Volume += (want - Media.Volume) * (want < Media.Volume ? 0.3 : 0.1);
            }
            VoiceTime(t);
        }

        private void VoiceTick()
        {
            if (_mic != null) _panel.Level(_mic.Level);
            if (_talk != Talk.Counts) { if (!_playing) VoiceTime(_pos); return; }
            double left = (_countsUntil - DateTime.UtcNow).TotalSeconds;
            if (left <= 0) { BeginTake(); return; }
            SubLine first = Spoken().FirstOrDefault(l => l.End > _recordFrom);
            _panel.State.Text = "Get ready";
            _panel.Say.Text = Math.Ceiling(left).ToString(Util.Inv);
            _panel.Say.Foreground = Ui.Brush(VoicePanel.Red);
            _panel.Next.Text = first == null ? "" : Plain(first);
            _panel.Part(1 - left / Math.Max(0.1, CountDown), VoicePanel.Red);
        }

        private static string Plain(SubLine l) { return System.Text.RegularExpressions.Regex.Replace(Util.StripTags(l.Text), @"\s+", " ").Trim(); }

        /// <summary>The lines that somebody can say. A sound like [door slams] isn't one.</summary>
        private IEnumerable<SubLine> Spoken() { return _doc.Lines.Where(l => !l.IsComment && l.End > l.Start && Plain(l).Length > 0 && !SpeechJob.IsNoise(Plain(l))).OrderBy(l => l.Start); }

        /// <summary>Shows what to say now and next.</summary>
        private void VoiceTime(double t)
        {
            VoicePanel p = _panel;
            p.Time.Text = Util.Time((long)t);
            if (_talk == Talk.Counts) return;
            List<SubLine> all = Spoken().Where(l => l.End > t).Take(3).ToList();
            SubLine now = all.FirstOrDefault(l => l.Start <= t);
            bool records = _talk == Talk.Records;
            if (all.Count == 0)
            {
                p.State.Text = _voiceNote ?? (records ? "Recording. Say what you want!" : _doc.Lines.Count == 0 || OnlySampleLine ? "Press the red button and talk. With subtitles you also see here what to say." : "No more subtitles after this.");
                p.Say.Text = p.Next.Text = "";
                p.Part(0, VoicePanel.Red);
                return;
            }
            SubLine show = now ?? all[0], next = all.FirstOrDefault(l => l != show);
            double wait = show.Start - t;
            p.State.Text = _voiceNote != null && !records && !_playing ? _voiceNote : now != null ? (records ? "Say it now" : _takes.Talks(t, 0) ? "Your voice" : "Not recorded yet") : records || _playing ? "In " + (wait / 1000).ToString("0.0", Util.Inv) + " seconds" : "Press the red button. After 3, 2, 1 the video starts, and you talk.";
            p.Say.Text = Plain(show);
            Color c = TimelineView.Visible(show);
            p.Say.Foreground = Ui.Brush(now != null || !(records || _playing) ? c : Ui.Mix(Ui.Panel, c, 0.5));
            p.Next.Text = next == null ? "" : Plain(next);
            // Before a line the bar fills up until it is time, and then it shows how much time is left.
            p.Part(now != null ? 1 - (t - show.Start) / show.Duration : 1 - Math.Min(1, wait / 3000), now != null ? c : VoicePanel.Red);
        }

        // ---------------------------------------------------------------- Saving

        private void SaveVoice(bool video)
        {
            if (_talk != Talk.No || _takes.All.Count == 0) return;
            Pause();
            bool picture = Media.HasVideo;
            string name = Path.GetFileNameWithoutExtension(_mediaPath);
            SaveFileDialog d = new SaveFileDialog
            {
                Title = Lang.T(!video ? "Save my voice" : picture ? "Save the video with my voice" : "Save the song with my voice"),
                Filter = !video ? "WAV (*.wav)|*.wav" : picture ? "MP4 (*.mp4)|*.mp4" : "M4A (*.m4a)|*.m4a",
                FileName = name + (video ? " voiceover" : " my voice"), InitialDirectory = Path.GetDirectoryName(_mediaPath)
            };
            if (d.ShowDialog(this) != true) return;
            SaveVoiceTo(d.FileName, video);
        }

        private void SaveVoiceTo(string to, bool video)
        {
            if (string.Equals(Path.GetFullPath(to), Path.GetFullPath(_mediaPath), StringComparison.OrdinalIgnoreCase)) { VoiceSays("Choose another name, so your video stays as it is."); return; }
            string media = _mediaPath;
            bool clear = _panel.Clear.IsChecked == true, picture = Media.HasVideo;
            double length = _videoLength;
            VoiceTakes takes = _takes;
            VideoSound kind = (VideoSound)Math.Max(0, _panel.Sound.SelectedIndex);
            string about = !video ? "Only your voice, as long as the video. In YouTube Studio you can add it as another language." : "The picture stays exactly as it is. Only the sound is new."
                + (SoundReader.CanRead ? "" : " The first time it downloads " + NewPc.Name + ".");
            VoiceSaveWindow w = new VoiceSaveWindow(about, job => job.SaveVoice(media, takes, clear, kind, length, picture, to)) { Owner = this, Length = length / 1000 };
            if (w.ShowDialog() == true) { VoiceSays("Saved " + Path.GetFileName(to)); Status("Saved " + to); }
        }
    }
}
