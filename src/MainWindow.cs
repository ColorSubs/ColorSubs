using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace YTColorSubtitles
{
    public partial class MainWindow : DarkWindow
    {
        private class Snapshot { public string Ass; public int Index; }

        private const double EditorSize = 20;
        private readonly FrameworkElement _root;
        private readonly ListView List;
        private readonly GridViewColumn TextColumn;
        private readonly RichTextBox Rich;
        private readonly TextBox Code, StartBox, EndBox, DurBox, FadeInBox, FadeOutBox;
        private readonly ComboBox FormatBox, StyleBox, FontBox, SizeBox, EdgeBox, KaraokeBox;
        private readonly ToggleButton BoldBtn, ItalicBtn, UnderlineBtn, CodeBtn;
        private readonly Border TextSwatch, EdgeSwatch, BoxSwatch, UnsungSwatch, ShiftSwatch;
        private readonly CheckBox BoxCheck, FadeCheck, ShakeCheck, ChromaCheck, ShiftCheck, GrowCheck;
        private readonly Slider SeekBar, ShakeSlider;
        private readonly TextBlock TimeText, StatusText, CountText, CodeNote;
        private readonly Button UndoBtn, RedoBtn, PlayBtn;
        private readonly FrameworkElement Editor, NoVideo, VideoArea, Stage, FormatBar, EffectPanel, Palette;
        private readonly MediaElement Media;
        private readonly PreviewView Preview;
        private readonly TimelineView Timeline;
        private readonly Dictionary<int, ToggleButton> _align;
        private readonly ColorPopup _picker = new ColorPopup();

        private SubDoc _doc;
        private RichLine _rich;
        private string _path, _suggestedName, _last, _saved, _lastKind;
        private int _lastIndex;
        private DateTime _lastCommit;
        private readonly Stack<Snapshot> _undo = new Stack<Snapshot>(), _redo = new Stack<Snapshot>();
        private bool _loading, _restoring, _syncBar, _codePreferred;

        private bool _playing, _hasVideo, _converting, _convertAgain;
        private double _pos, _playFrom, _stopAt = -1, _videoLength;
        private readonly Stopwatch _clock = new Stopwatch();
        private readonly DispatcherTimer _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        private Point? _dragOrigin;
        private RichLine _timelineRich;
        private long _timelineStart, _timelineLength;
        private string _mediaPath;
        public static readonly string MediaFilter = MediaFiles.Filter;
        private MediaCopy _copying;
        private SoundReader _reading;
        private readonly PresetPanel _presets = new PresetPanel();
        private FancyLook _fancy;
        private OverviewView _overview;
        /// <summary>The subtitle file that the video is remembered for: the one that was opened or saved last.</summary>
        private string _fileKey;
        private double _resumeAt = -1;
        private bool _playsCopy, _copiedTwice;

        private T Get<T>(string name) where T : class
        {
            T t = _root.FindName(name) as T;
            if (t == null) throw new InvalidOperationException("Missing control: " + name);
            return t;
        }

        public MainWindow()
        {
            Width = 1320; Height = 830; MinWidth = 1250; MinHeight = 640;
            AllowDrop = true;
            using (Stream s = typeof(MainWindow).Assembly.GetManifestResourceStream("MainWindow.xaml"))
                _root = (FrameworkElement)XamlReader.Load(s);
            Content = _root;
            using (Stream s = typeof(MainWindow).Assembly.GetManifestResourceStream("app.ico"))
                if (s != null) Icon = System.Windows.Media.Imaging.BitmapFrame.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);

            List = Get<ListView>("List"); TextColumn = Get<GridViewColumn>("TextColumn"); Rich = Get<RichTextBox>("Rich"); Code = Get<TextBox>("Code");
            StartBox = Get<TextBox>("StartBox"); EndBox = Get<TextBox>("EndBox"); DurBox = Get<TextBox>("DurBox"); FadeInBox = Get<TextBox>("FadeInBox"); FadeOutBox = Get<TextBox>("FadeOutBox");
            FormatBox = Get<ComboBox>("FormatBox"); StyleBox = Get<ComboBox>("StyleBox"); FontBox = Get<ComboBox>("FontBox"); SizeBox = Get<ComboBox>("SizeBox"); EdgeBox = Get<ComboBox>("EdgeBox"); KaraokeBox = Get<ComboBox>("KaraokeBox");
            BoldBtn = Get<ToggleButton>("BoldBtn"); ItalicBtn = Get<ToggleButton>("ItalicBtn"); UnderlineBtn = Get<ToggleButton>("UnderlineBtn"); CodeBtn = Get<ToggleButton>("CodeBtn");
            TextSwatch = Get<Border>("TextSwatch"); EdgeSwatch = Get<Border>("EdgeSwatch"); BoxSwatch = Get<Border>("BoxSwatch"); UnsungSwatch = Get<Border>("UnsungSwatch"); ShiftSwatch = Get<Border>("ShiftSwatch");
            BoxCheck = Get<CheckBox>("BoxCheck"); FadeCheck = Get<CheckBox>("FadeCheck"); ShakeCheck = Get<CheckBox>("ShakeCheck"); ChromaCheck = Get<CheckBox>("ChromaCheck"); ShiftCheck = Get<CheckBox>("ShiftCheck"); GrowCheck = Get<CheckBox>("GrowCheck");
            SeekBar = Get<Slider>("SeekBar"); ShakeSlider = Get<Slider>("ShakeSlider");
            TimeText = Get<TextBlock>("TimeText"); StatusText = Get<TextBlock>("StatusText"); CountText = Get<TextBlock>("CountText"); CodeNote = Get<TextBlock>("CodeNote");
            UndoBtn = Get<Button>("UndoBtn"); RedoBtn = Get<Button>("RedoBtn"); PlayBtn = Get<Button>("PlayBtn");
            Editor = Get<FrameworkElement>("Editor"); NoVideo = Get<FrameworkElement>("NoVideo"); VideoArea = Get<FrameworkElement>("VideoArea"); Stage = Get<FrameworkElement>("Stage");
            FormatBar = Get<FrameworkElement>("FormatBar"); EffectPanel = Get<FrameworkElement>("EffectPanel"); Palette = Get<FrameworkElement>("Palette");
            Media = Get<MediaElement>("Media"); Preview = Get<PreviewView>("Preview"); Timeline = Get<TimelineView>("Timeline");
            _fancy = new FancyLook((Grid)_root, Get<System.Windows.Shapes.Rectangle>("PeopleLine"), Get<Grid>("VideoArea"));
            Preview.Mood += c => _fancy.Around(c);
            Loaded += delegate { _fancy.Open(); };
            FancyLook.SwitchedOn += _fancy.Open;
            Closed += delegate { FancyLook.SwitchedOn -= _fancy.Open; };
            _align = StyleWindow.FillAlignGrid(Get<UniformGrid>("AlignGrid"), SetAlign);

            FillChoices();
            WireToolbar();
            WireFind();
            WireVoice();
            WireSizes();
            WireSounds();
            WireSpelling();
            WireCaps();
            WireRescue();
            Get<Button>("NamesBtn").Click += delegate { ShowNames(); };
            Get<ToggleButton>("OriginalBtn").Click += delegate { AppSettings.Set("sidebyside", Get<ToggleButton>("OriginalBtn").IsChecked == true ? "1" : "0"); ShowOriginals(); };
            Get<ToggleButton>("BothBtn").Click += delegate
            {
                _doc.Both = Get<ToggleButton>("BothBtn").IsChecked == true;
                Commit(null);
                Status(_doc.Both ? "Both languages are on the video now, and in the files you export." : "Only the translation is on the video now.");
            };
            WireMini();
            WireChecking();
            WireTracks();
            WireLinks();
            WireMagic();
            WireBadges();
            WireColorAll();
            Get<Button>("BugBtn").Click += delegate { ReportBug(); };
            Get<Button>("IdeaBtn").Click += delegate { TellIdea(); };
            WireEditor();
            WirePlayer();
            PreviewKeyDown += OnKey;
            PreviewDragOver += (o, e) => { string text = e.Data.GetData(DataFormats.UnicodeText) as string; if (e.Data.GetDataPresent(DataFormats.FileDrop) || (text != null && TubeLink.IdOf(text) != null)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
            PreviewDrop += (o, e) =>
            {
                string text = e.Data.GetData(DataFormats.UnicodeText) as string;
                if (text != null && TubeLink.IdOf(text) != null) { e.Handled = true; LoadLink(text); return; }
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null) return;
                e.Handled = true;
                foreach (string f in files.Take(2)) OpenAny(f);
            };
            Closing += (o, e) => { if (!_ending && !ConfirmDiscard()) e.Cancel = true; else RememberVideo(); };
            Closed += delegate { CompositionTarget.Rendering -= OnFrame; Media.Close(); if (_copying != null) _copying.Cancel(); StopSound(); };
            LoadDoc(NewDoc(), null, null);
            Look.Changed += NewColors;
            Closed += delegate { Look.Changed -= NewColors; };
            NewColors();
        }

        /// <summary>Paints everything again that doesn't follow the theme by itself.</summary>
        private void NewColors()
        {
            Get<FrameworkElement>("PeopleLine").Visibility = Look.ShowLine && !_full ? Visibility.Visible : Visibility.Collapsed;
            _fancy.NewColors();
            if (_full) _fancy.HideLine();
            foreach (SubLine l in _doc.Lines) l.RefreshLook();
            LoadEditor();
            Timeline.NewColors();
            if (_overview != null) _overview.Refresh();
        }

        // ------------------------------------------------------------------ Setup

        private void FillChoices()
        {
            FormatBox.Items.Add("Advanced Sub Station Alpha");
            FormatBox.Items.Add("YouTube colored (.ytt)");
            FormatBox.Items.Add("SubRip (.srt)");
            FormatBox.SelectedIndex = 0;
            foreach (string f in Ui.YouTubeFonts)
                FontBox.Items.Add(new ComboBoxItem { Content = f, FontFamily = Ui.Family(f), Tag = f });
            string group = null;
            foreach (FancyFont f in FancyFonts.All)
            {
                if (f.Group != group) 
                {
                    ComboBoxItem head = new ComboBoxItem { Content = group = f.Group, IsEnabled = false, FontSize = 12, Padding = new Thickness(9, 10, 9, 2) };
                    head.SetResourceReference(ForegroundProperty, "Dim");
                    FontBox.Items.Add(head);
                }
                FontBox.Items.Add(new ComboBoxItem { Content = FancyFonts.Write(f.Label, f), FontFamily = Ui.Symbols, FontSize = 14, Tag = f.Name, ToolTip = f.Label });
            }
            foreach (string s in new[] { "None", "Outline glow", "Soft shadow", "Hard shadow", "Bevel" }) EdgeBox.Items.Add(s);
            foreach (string s in Ui.WordEffects) KaraokeBox.Items.Add(s);
            foreach (string q in ColorPopup.Quick)
            {
                Color c = Ui.Hex(q);
                Button b = new Button { Background = Ui.Brush(c), ToolTip = "Text color " + q };
                b.SetResourceReference(StyleProperty, "Swatch");
                AutomationProperties.SetName(b, "Text color " + q);
                b.Click += delegate { SetTextColor(c, null, WhereColorGoes()); };
                ((Panel)Palette).Children.Add(b);
            }
            for (int i = 0; i < CrewPreset.People.Length; i++)
            {
                CrewPerson who = CrewPreset.People[i];
                Button b = new Button { Background = Ui.Brush(who.Color), ToolTip = "Color Crew, " + who.Name + (i < 9 ? " (Ctrl+" + (i + 1) + ")" : "") + ". Hold Shift to swap two people in the whole file." };
                b.SetResourceReference(StyleProperty, "Dot");
                AutomationProperties.SetName(b, "Color Crew, " + who.Name);
                b.Click += delegate { Get<Popup>("CrewPopup").IsOpen = false; if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) SwapPeople(who); else ApplyCrew(who); };
                Get<Panel>(i < CrewPreset.InRow ? "CrewDots" : "CrewMore").Children.Add(b);
            }
            Popup more = Get<Popup>("CrewPopup");
            more.PlacementTarget = Get<Button>("CrewMoreBtn");
            Get<Button>("CrewMoreBtn").Click += delegate { more.IsOpen = true; };
            Style noGap = new Style(typeof(Paragraph));
            noGap.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0)));
            Rich.Resources.Add(typeof(Paragraph), noGap);
        }

        private void WireToolbar()
        {
            Get<Button>("NewBtn").Click += delegate { NewFile(); };
            Get<Button>("OpenBtn").Click += delegate { OpenFile(); };
            Get<Button>("SaveBtn").Click += delegate { Save(); };
            Get<Button>("VideoBtn").Click += delegate { OpenVideo(); };
            Get<Button>("SpeechBtn").Click += delegate { SpeechToText(); };
            Get<Button>("SongBtn").Click += delegate { MakeSong(); };
            Get<Button>("TranslateBtn").Click += delegate { Translate(); };
            Get<Button>("FixBtn").Click += delegate { FixAll(); };
            Popup export = Get<Popup>("ExportPopup");
            Button first = Get<Button>("ExportYouTubeBtn");
            CheckBox colors = Get<CheckBox>("SrtColorsCheck"), sendAll = Get<CheckBox>("SendAllCheck");
            sendAll.Click += delegate { AppSettings.Set("sendall", sendAll.IsChecked == true ? "1" : "0"); };
            export.PlacementTarget = Get<Button>("ExportBtn");
            // The button is at the right side of the window, so the list opens to the left.
            export.CustomPopupPlacementCallback = (size, target, offset) => new[] { new CustomPopupPlacement(new Point(target.Width - size.Width, target.Height), PopupPrimaryAxis.Horizontal) };
            Get<Button>("ExportBtn").Click += delegate
            {
                colors.IsChecked = AppSettings.SrtColors;
                sendAll.IsChecked = AppSettings.Get("sendall", "0") == "1";
                export.IsOpen = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => first.Focus()));
            };
            export.Child.PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape) { export.IsOpen = false; e.Handled = true; } };
            first.Click += delegate { export.IsOpen = false; ExportYouTube(); };
            Get<Button>("SendYouTubeBtn").Click += delegate { export.IsOpen = false; SendToYouTube(); };
            Get<Button>("VideoPageBtn").Click += delegate { export.IsOpen = false; TitleAndAbout(); };
            Get<Button>("ExportSrtBtn").Click += delegate { export.IsOpen = false; ExportSrt(); };
            colors.Click += delegate { AppSettings.SrtColors = colors.IsChecked == true; };
            Get<Button>("UpdateBtn").Click += delegate { Update(); };
            Get<Button>("SettingsBtn").Click += delegate { OpenSettings(); };
            Get<Button>("HelpBtn").Click += delegate { StartTour(); };
            WireUpdates();
            UndoBtn.Click += delegate { Undo(); };
            RedoBtn.Click += delegate { Redo(); };
            Get<Button>("AddBtn").Click += delegate { AddLine(_pos); };
            Get<Button>("CopyBtn").Click += delegate { Duplicate(); };
            Get<Button>("DeleteBtn").Click += delegate { DeleteLines(); };
            _presets.Picked += ApplyPreset;
            _presets.Closed += delegate { ShowPresets(false); };
            _presets.Save += SavePreset;
            _presets.Remove += RemovePreset;
            Get<Border>("PresetHost").Child = _presets;
            Get<ToggleButton>("PresetsBtn").Click += delegate { ShowPresets(Get<ToggleButton>("PresetsBtn").IsChecked == true); };
            List.SelectionChanged += delegate
            {
                if (_restoring) return;
                _leaveNames = false;
                // Undo goes back to the line that was selected right before the change.
                _lastIndex = List.SelectedIndex;
                LoadEditor();
                if (Selected.Count == 1 && !_playing) ShowLine(Current);
                Timeline.InvalidateVisual();
            };
            List.SizeChanged += delegate { ShowOriginals(); };
            List.MouseDoubleClick += (o, e) => { if (Current != null) { Seek(Current.Start); FocusText(); } };
        }

        private void WireEditor()
        {
            Rich.TextChanged += delegate { if (!_loading) ReadText(); };
            Rich.SelectionChanged += delegate { if (!_loading) ShowFormatState(); };
            DataObject.AddPastingHandler(Rich, (o, e) =>
            {
                // Paste plain text only, so other programs' fonts and colors don't leak in.
                string t = e.DataObject.GetData(DataFormats.UnicodeText) as string;
                e.CancelCommand();
                if (t != null) Insert(t.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n'));
            });
            Code.TextChanged += delegate
            {
                if (_loading || Current == null) return;
                Current.Text = Code.Text.Replace("\r", "").Replace("\n", "\\N");
                Commit("code" + Current.Index);
            };
            CodeBtn.Click += delegate { _codePreferred = CodeBtn.IsChecked == true; LoadEditor(); };
            BoldBtn.Click += delegate { Toggle('b'); };
            ItalicBtn.Click += delegate { Toggle('i'); };
            UnderlineBtn.Click += delegate { Toggle('u'); };
            Get<Button>("TextColorBtn").Click += delegate
            {
                if (_rich == null) return;
                ColorGoal goal = WhereColorGoes();
                _picker.Open(Get<Button>("TextColorBtn"), FirstRun().Text ?? Current.StyleObject.Primary, true, c => SetTextColor(c, "textcolor", goal), "Style color", () => { if (goal.All) SetTextColor(Current.StyleObject.Primary, null, goal); else EditRuns(null, (r, st) => r.Text = null); });
            };
            Get<Button>("EdgeColorBtn").Click += delegate
            {
                if (_rich == null) return;
                ColorGoal goal = WhereColorGoes();
                _picker.Open(Get<Button>("EdgeColorBtn"), FirstRun().Edge ?? Current.StyleObject.EdgeColor, false, c => SetEdgeColor(c, goal), "Style color", () => EditRuns(null, (r, st) => r.Edge = null, goal));
            };
            Get<Button>("BoxColorBtn").Click += delegate
            {
                if (_rich == null) return;
                ColorGoal goal = WhereColorGoes();
                _picker.Open(Get<Button>("BoxColorBtn"), FirstRun().Box ?? Current.StyleObject.BoxColor, true, c => SetBoxColor(c, goal), "Style color", () => EditRuns(null, (r, st) => r.Box = null, goal));
            };
            Get<Button>("RainbowBtn").Click += delegate { ColorLetters(t => Util.FromHsv(t * 300, 0.85, 1)); };
            Get<Button>("GradientBtn").Click += delegate
            {
                if (_rich == null) return;
                Color from = Util.Solid(FirstRun().Text ?? Current.StyleObject.Primary);
                double h, s, v;
                Util.ToHsv(from, out h, out s, out v);
                Color to = s < 0.15 ? Ui.Hex("#FF2D95") : Util.FromHsv(h + 60, Math.Max(0.6, s), 1);
                Action<Color> blend = c => ColorLetters(t => Color.FromRgb((byte)(from.R + (c.R - from.R) * t), (byte)(from.G + (c.G - from.G) * t), (byte)(from.B + (c.B - from.B) * t)), "gradient");
                blend(to);
                _picker.Open(Get<Button>("GradientBtn"), to, false, blend, null, null);
            };
            Get<Button>("DashBtn").Click += delegate { ToggleDashes(); };
            Popup notes = Get<Popup>("NotesPopup");
            notes.PlacementTarget = Get<Button>("NotesBtn");
            Get<Button>("NotesBtn").Click += delegate { ShowNotePlace(); notes.IsOpen = true; };
            foreach (Control text in new Control[] { Rich, Code }) text.GotKeyboardFocus += delegate { _inText = true; };
            List.GotKeyboardFocus += delegate { _inText = false; };
            foreach (string note in MusicNotes)
            {
                // The buttons don't take the focus, so the cursor stays where the note has to go.
                Button b = new Button { Content = note, FontSize = 22, Width = 44, Height = 42, Padding = new Thickness(0), Margin = new Thickness(2, 0, 2, 0), Focusable = false };
                AutomationProperties.SetName(b, "Note " + note);
                string n = note;
                b.Click += delegate { ClickNote(n); };
                Get<Panel>("NoteGrid").Children.Add(b);
            }
            Get<Button>("AroundBtn").Click += delegate
            {
                NotePlace place = PlaceForNotes();
                if (place == NotePlace.Words) NotesOnWords(null);
                else NotesOnLines(place == NotePlace.Cursor ? MusicNotes[0] : null);
                ShowNotePlace();
            };
            Get<Button>("ClearBtn").Click += delegate
            {
                EditRuns(null, (r, st) => { r.Text = r.Edge = r.Box = null; r.B = r.I = r.U = null; r.Font = null; r.Size = null; });
            };
            FontBox.SelectionChanged += delegate
            {
                if (_loading || FontBox.SelectedItem == null) return;
                string f = (string)((ComboBoxItem)FontBox.SelectedItem).Tag;
                if (f == null) { ShowFormatState(); return; }
                EditRuns(null, (r, st) => r.Font = Ui.YouTubeFont(st.Font) == f ? null : f);
                if (FancyFonts.Find(f) != null) Status("You keep typing normal letters. The video shows them in this font.");
            };
            SizeBox.SelectionChanged += delegate
            {
                if (_loading || SizeBox.SelectedItem == null) return;
                double size = Math.Round(_doc.BaseStyle.Size * Util.ParseNum(((string)SizeBox.SelectedItem).TrimEnd('%'), 100) / 100, 2);
                EditRuns(null, (r, st) => r.Size = Math.Abs(st.Size - size) < 0.01 ? (double?)null : size);
            };

            TimeBox(StartBox, () => Current.Start, ms => SetTimes(Current, ms, Math.Max(Current.End, ms + 100), "start"));
            TimeBox(EndBox, () => Current.End, ms => SetTimes(Current, Math.Min(Current.Start, Math.Max(0, ms - 100)), ms, "end"));
            TimeBox(DurBox, () => Current.Duration, ms => SetTimes(Current, Current.Start, Current.Start + Math.Max(100, ms), "dur"));
            Get<Button>("SetStartBtn").Click += delegate { SetStartHere(); };
            Get<Button>("SetEndBtn").Click += delegate { SetEndHere(); };
            StyleBox.SelectionChanged += delegate
            {
                if (_loading || StyleBox.SelectedItem == null) return;
                SubStyle st = (SubStyle)((ComboBoxItem)StyleBox.SelectedItem).Tag;
                CrewPerson who = CrewPreset.PersonOf(st);
                if (who != null && st.Name == who.StyleName) { ApplyCrew(who); return; }
                Preset preset = Presets.Of(st);
                if (preset != null && st.Name == preset.Name) { ApplyPreset(preset); return; }
                foreach (SubLine l in Selected) ChangeStyle(l, st);
                LoadEditor();
                Commit(null);
            };
            Get<Button>("StylesBtn").Click += delegate { EditStyles(); };

            Get<Button>("ResetPosBtn").Click += delegate { EditLines(null, (r, st) => { r.Align = null; r.PosX = r.PosY = null; }); };
            EdgeBox.SelectionChanged += delegate { if (!_loading && EdgeBox.SelectedIndex >= 0 && EdgeBox.SelectedIndex < 5) SetLook(EdgeFromIndex(EdgeBox.SelectedIndex), null); };
            BoxCheck.Click += delegate { SetLook(null, BoxCheck.IsChecked == true); };
            KaraokeBox.SelectionChanged += delegate
            {
                if (_loading) return;
                KaraokeMode mode = (KaraokeMode)Math.Max(0, KaraokeBox.SelectedIndex);
                EditLines(null, (r, st) => SetEffect(r, st, mode));
                if (mode != KaraokeMode.None && _rich != null && !_rich.Advanced && _rich.Words == null)
                    Status("Word times are an even guess. Speech to text can time them to the voice in your video.");
            };
            Get<Button>("UnsungBtn").Click += delegate
            {
                if (_rich == null) return;
                bool unsung = UsesUnsung(_rich.Karaoke);
                _picker.Open(Get<Button>("UnsungBtn"), unsung ? _rich.Unsung : _rich.Sung, false, c => EditLines("wordcolor", (r, st) => { if (unsung) r.Unsung = c; else r.Sung = c; }), null, null);
            };
            Action fade = () =>
            {
                bool on = FadeCheck.IsChecked == true;
                int fin = Math.Max(0, Util.ParseInt(FadeInBox.Text, 200)), fout = Math.Max(0, Util.ParseInt(FadeOutBox.Text, 200));
                if (on && fin + fout == 0) fin = fout = 200;
                EditLines(null, (r, st) => { r.FadeIn = on ? fin : 0; r.FadeOut = on ? fout : 0; });
            };
            FadeCheck.Click += delegate { fade(); };
            foreach (TextBox box in new[] { FadeInBox, FadeOutBox })
            {
                box.LostFocus += delegate { if (!_loading && FadeCheck.IsChecked == true) fade(); };
                box.KeyDown += (o, e) => { if (e.Key == Key.Enter) { FadeCheck.IsChecked = true; fade(); e.Handled = true; } };
            }
            ShakeCheck.Click += delegate { EditLines(null, (r, st) => r.Shake = ShakeCheck.IsChecked == true ? (int)ShakeSlider.Value : 0); };
            ShakeSlider.ValueChanged += delegate { if (!_loading && ShakeCheck.IsChecked == true) EditLines("shake", (r, st) => r.Shake = (int)ShakeSlider.Value); };
            GrowCheck.Click += delegate { EditLines(null, (r, st) => r.Grow = GrowCheck.IsChecked == true); };
            ChromaCheck.Click += delegate { EditLines(null, (r, st) => r.Chroma = ChromaCheck.IsChecked == true); };
            ShiftCheck.Click += delegate { Color c = ((SolidColorBrush)ShiftSwatch.Background).Color; EditLines(null, (r, st) => r.ShiftTo = ShiftCheck.IsChecked == true ? c : (Color?)null); };
            Get<Button>("ShiftBtn").Click += delegate
            {
                if (_rich == null) return;
                _picker.Open(Get<Button>("ShiftBtn"), ((SolidColorBrush)ShiftSwatch.Background).Color, false, c => EditLines("shift", (r, st) => r.ShiftTo = c), null, null);
            };
        }

        private void TimeBox(TextBox box, Func<long> read, Action<long> write)
        {
            Action commit = () =>
            {
                if (_loading || Current == null) return;
                long ms;
                if (Util.TryTime(box.Text, out ms)) { if (ms != read()) write((ms + 5) / 10 * 10); }
                else Status("\"" + box.Text + "\" isn't a time. Use 0:00:01.50 or 1.5.");
                ShowTimes();
            };
            box.LostFocus += delegate { commit(); };
            box.KeyDown += (o, e) => { if (e.Key == Key.Enter) { commit(); box.SelectAll(); e.Handled = true; } };
            box.PreviewMouseWheel += (o, e) =>
            {
                if (Current == null) return;
                write(Math.Max(0, read() + (e.Delta > 0 ? 100 : -100)));
                ShowTimes();
                e.Handled = true;
            };
        }

        // ------------------------------------------------------------------ Current line

        private SubLine Current { get { return List.SelectedItem as SubLine; } }
        private List<SubLine> Selected { get { return List.SelectedItems.Cast<SubLine>().OrderBy(l => l.Index).ToList(); } }

        private static EdgeType EdgeFromIndex(int i) { return new[] { EdgeType.None, EdgeType.Glow, EdgeType.Soft, EdgeType.Hard, EdgeType.Bevel }[i]; }

        private void Status(string s) { StatusText.Text = s; }

        private void FocusText()
        {
            if (Code.IsVisible) { Code.Focus(); return; }
            Rich.Focus();
        }

        private void LoadEditor()
        {
            SubLine l = Current;
            ShowFollow();
            bool was = _loading;
            _loading = true;
            if (_presets.IsVisible) _presets.Show(Selected.Count, l == null ? null : Presets.Of(l.StyleObject));
            CheckWords();
            Editor.IsEnabled = l != null;
            if (l == null)
            {
                _rich = null;
                Rich.Document.Blocks.Clear();
                Code.Text = StartBox.Text = EndBox.Text = DurBox.Text = "";
                _loading = was;
                return;
            }
            SubStyle st = l.StyleObject;
            _rich = RichLine.Parse(l.Text, st, l.Duration);
            bool code = _rich.Advanced || _codePreferred;
            CodeBtn.IsChecked = code;
            CodeBtn.IsEnabled = !_rich.Advanced;
            Code.Visibility = code ? Visibility.Visible : Visibility.Collapsed;
            Rich.Visibility = code ? Visibility.Collapsed : Visibility.Visible;
            CodeNote.Visibility = _rich.Advanced ? Visibility.Visible : Visibility.Collapsed;
            if (Code.Text.Replace("\r", "").Replace("\n", "\\N") != l.Text) Code.Text = l.Text;
            if (!_rich.Advanced) FillRich(_rich, st);

            ShowCheck();
            TextBlock before = Get<TextBlock>("OriginalText");
            before.Text = l.Original == null ? "" : Lang.T("Before:") + " " + l.Original.Replace('\n', ' ');
            before.Visibility = l.Original == null ? Visibility.Collapsed : Visibility.Visible;
            ShowTimes();
            StyleBox.Items.Clear();
            foreach (SubStyle s in _doc.Styles)
            {
                ComboBoxItem i = new ComboBoxItem { Content = StyleWindow.Sample(s), Tag = s };
                StyleBox.Items.Add(i);
                if (s == st) StyleBox.SelectedItem = i;
            }
            bool buttons = !_rich.Advanced;
            FormatBar.IsEnabled = Palette.IsEnabled = EffectPanel.IsEnabled = true;
            foreach (UIElement e in ((Panel)FormatBar).Children) if (e != CodeBtn && e != CapsBtn && !(e is Popup)) e.IsEnabled = buttons;
            Palette.IsEnabled = EffectPanel.IsEnabled = buttons;
            Palette.Opacity = buttons ? 1 : 0.4;
            EffectPanel.Opacity = buttons ? 1 : 0.7;

            int align = _rich.Align ?? st.Alignment;
            foreach (KeyValuePair<int, ToggleButton> kv in _align) kv.Value.IsChecked = kv.Key == align;
            while (EdgeBox.Items.Count > 5) EdgeBox.Items.RemoveAt(5);
            int edge = Array.IndexOf(new[] { EdgeType.None, EdgeType.Glow, EdgeType.Soft, EdgeType.Hard, EdgeType.Bevel }, st.Edge);
            if (edge < 0) { EdgeBox.Items.Add("Several (from style)"); edge = 5; }
            EdgeBox.SelectedIndex = edge;
            BoxCheck.IsChecked = st.HasBox;
            KaraokeBox.SelectedIndex = (int)_rich.Karaoke;
            Button effectColor = Get<Button>("UnsungBtn");
            effectColor.IsEnabled = buttons && _rich.Karaoke > KaraokeMode.WordByWord;
            effectColor.ToolTip = UsesUnsung(_rich.Karaoke) ? "Color of words that haven't been sung yet" : "Color of the word being sung";
            UnsungSwatch.Background = Ui.Brush(UsesUnsung(_rich.Karaoke) ? _rich.Unsung : _rich.Sung);
            FadeCheck.IsChecked = _rich.FadeIn + _rich.FadeOut > 0;
            FadeInBox.Text = (FadeCheck.IsChecked == true ? _rich.FadeIn : 200).ToString(Util.Inv);
            FadeOutBox.Text = (FadeCheck.IsChecked == true ? _rich.FadeOut : 200).ToString(Util.Inv);
            ShakeCheck.IsChecked = _rich.Shake > 0;
            ShakeSlider.Value = _rich.Shake > 0 ? _rich.Shake : 14;
            ChromaCheck.IsChecked = _rich.Chroma;
            GrowCheck.IsChecked = _rich.Grow;
            ShiftCheck.IsChecked = _rich.ShiftTo != null;
            if (_rich.ShiftTo != null || ShiftSwatch.Background == null) ShiftSwatch.Background = Ui.Brush(_rich.ShiftTo ?? Ui.Hex("#FF2D95"));
            _loading = was;
            ShowFormatState();
        }

        private void ShowTimes()
        {
            if (Current == null) return;
            StartBox.Text = Current.StartText;
            EndBox.Text = Current.EndText;
            DurBox.Text = Current.DurationText;
        }

        private void FillRich(RichLine rl, SubStyle st)
        {
            FlowDocument d = Rich.Document;
            Color text = Util.Solid(st.Primary), bg = Ui.Mix(Ui.Field, Ui.Panel, 0.5);
            if (st.HasBox) bg = Blend(st.BoxColor, Ui.Hex("#3A3A3A"));
            if (Math.Abs(Util.Luma(text) - Util.Luma(bg)) < 0.25) bg = Util.Luma(text) < 0.5 ? Ui.Hex("#D0D0D0") : Ui.Hex("#262626");
            Rich.Background = Ui.Brush(bg);
            Rich.CaretBrush = Util.Luma(bg) > 0.5 ? Brushes.Black : Brushes.White;
            d.Blocks.Clear();
            d.PagePadding = new Thickness(2, 0, 2, 0);
            d.FontFamily = Ui.Family(st.Font);
            d.FontSize = EditorSize;
            d.Foreground = Ui.Brush(st.Primary);
            d.FontWeight = st.Bold ? FontWeights.Bold : FontWeights.Normal;
            d.FontStyle = st.Italic ? FontStyles.Italic : FontStyles.Normal;
            Paragraph p = new Paragraph();
            d.Blocks.Add(p);
            foreach (RunFmt r in rl.Runs)
            {
                string[] parts = r.T.Split('\n');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0) { p = new Paragraph(); d.Blocks.Add(p); }
                    if (parts[i].Length == 0) continue;
                    Run run = new Run(parts[i])
                    {
                        Foreground = Ui.Brush(r.Text ?? st.Primary),
                        FontFamily = Ui.Family(r.Font ?? st.Font),
                        FontSize = Math.Max(8, Math.Min(72, EditorSize * (r.Size ?? st.Size) / st.Size)),
                        FontWeight = (r.B ?? st.Bold) ? FontWeights.Bold : FontWeights.Normal,
                        FontStyle = (r.I ?? st.Italic) ? FontStyles.Italic : FontStyles.Normal,
                        TextDecorations = (r.U ?? st.Underline) ? TextDecorations.Underline : new TextDecorationCollection()
                    };
                    if (r.Box != null) run.Background = Ui.Brush(r.Box.Value);
                    // The text box has no "edge color" of its own. This unused font feature carries it along while you type.
                    if (r.Edge != null) Typography.SetAnnotationAlternates(run, ToInt(r.Edge.Value) + 1);
                    p.Inlines.Add(run);
                }
            }
            // A selection of the text before would otherwise go on over all of the new one.
            Rich.CaretPosition = d.ContentStart;
        }

        private static int ToInt(Color c) { return c.R << 16 | c.G << 8 | c.B; }

        private static Color Blend(Color top, Color under)
        {
            double a = top.A / 255.0;
            return Color.FromRgb((byte)(top.R * a + under.R * (1 - a)), (byte)(top.G * a + under.G * (1 - a)), (byte)(top.B * a + under.B * (1 - a)));
        }

        private void ReadText()
        {
            SubLine l = Current;
            if (l == null || _rich == null) return;
            SubStyle st = l.StyleObject;
            List<RunFmt> old = _rich.Runs, runs = new List<RunFmt>();
            bool first = true;
            foreach (Block b in Rich.Document.Blocks)
            {
                if (!first) runs.Add((runs.Count > 0 ? runs[runs.Count - 1] : old.Count > 0 ? old[0] : new RunFmt()).With("\n"));
                first = false;
                Paragraph p = b as Paragraph;
                if (p != null) Collect(p.Inlines, runs, st);
            }
            string was = _rich.Plain;
            _rich.Runs = runs;
            _rich.Retime(was, l.Duration);
            l.Text = _rich.ToAss(st, l.Duration);
            if (l.Unsure != null && was != _rich.Plain) { KeepMarks(l, was, _rich.Plain); ShowCheck(); }
            if (was != _rich.Plain) { Commit("type" + l.Index); if (TypedName(l)) return; }
            // Typing the same text back must not rewrite the code of a line that was only looked at.
            _loading = true;
            if (Code.Text != l.Text) Code.Text = l.Text;
            _loading = false;
            Commit("type" + l.Index);
        }

        private static void Collect(InlineCollection inlines, List<RunFmt> runs, SubStyle st)
        {
            foreach (Inline i in inlines)
            {
                Span span = i as Span;
                if (span != null) { Collect(span.Inlines, runs, st); continue; }
                if (i is LineBreak) { runs.Add((runs.Count > 0 ? runs[runs.Count - 1] : new RunFmt()).With("\n")); continue; }
                Run run = i as Run;
                if (run == null || run.Text.Length == 0) continue;
                RunFmt r = new RunFmt { T = Util.SafeText(run.Text) };
                SolidColorBrush fg = run.Foreground as SolidColorBrush, bg = run.Background as SolidColorBrush;
                if (fg != null && fg.Color != st.Primary) r.Text = fg.Color;
                if (bg != null && bg.Color != st.Outline) r.Box = bg.Color;
                int edge = Typography.GetAnnotationAlternates(run);
                if (edge > 0) r.Edge = Color.FromRgb((byte)((edge - 1) >> 16), (byte)((edge - 1) >> 8), (byte)(edge - 1));
                bool bold = run.FontWeight.ToOpenTypeWeight() >= 600, italic = run.FontStyle != FontStyles.Normal;
                if (bold != st.Bold) r.B = bold;
                if (italic != st.Italic) r.I = italic;
                if (run.ReadLocalValue(Inline.TextDecorationsProperty) != DependencyProperty.UnsetValue)
                {
                    bool under = run.TextDecorations != null && run.TextDecorations.Count > 0;
                    if (under != st.Underline) r.U = under;
                }
                string font = Ui.AllFonts.FirstOrDefault(f => Ui.Family(f).Source == run.FontFamily.Source);
                if (font != null && font != Ui.YouTubeFont(st.Font)) r.Font = font;
                double size = Math.Round(st.Size * run.FontSize / EditorSize, 2);
                if (Math.Abs(size - st.Size) > 0.05) r.Size = size;
                runs.Add(r);
            }
        }

        private int OffsetOf(TextPointer p)
        {
            return new TextRange(Rich.Document.ContentStart, p).Text.Replace("\r\n", "\n").Length;
        }

        private TextPointer PointerAt(int offset)
        {
            TextPointer p = Rich.Document.ContentStart;
            while (p != null)
            {
                TextPointerContext c = p.GetPointerContext(LogicalDirection.Forward);
                if (c == TextPointerContext.Text)
                {
                    int len = p.GetTextInRun(LogicalDirection.Forward).Length;
                    if (offset <= len) return p.GetPositionAtOffset(offset);
                    offset -= len;
                }
                else if (c == TextPointerContext.ElementEnd && p.Parent is Paragraph)
                {
                    if (offset == 0) return p;
                    offset--;
                }
                p = p.GetNextContextPosition(LogicalDirection.Forward);
            }
            return Rich.Document.ContentEnd;
        }

        private void Insert(string text)
        {
            if (_rich == null) return;
            Rich.BeginChange();
            Rich.Selection.Text = "";
            Rich.EndChange();
            int at = OffsetOf(Rich.CaretPosition);
            RunFmt look = LookAt(at);
            string was = _rich.Plain;
            _rich.Slice(at, at);
            int p = 0, i = 0;
            while (i < _rich.Runs.Count && p < at) p += _rich.Runs[i++].T.Length;
            _rich.Runs.Insert(i, look.With(Util.SafeText(text)));
            _rich.Retime(was, Current.Duration);
            Current.Text = _rich.ToAss(Current.StyleObject, Current.Duration);
            LoadEditor();
            Rich.CaretPosition = PointerAt(at + text.Length);
            Commit(null);
        }

        public static readonly string[] MusicNotes = { "\u266A", "\u266B", "\u266C", "\u2669" };

        // ------------------------------------------------------------------ Music notes

        private enum NotePlace { Cursor, Words, Lines }

        /// <summary>True when the user was last in the text of a line, false when it was the list or the timeline.</summary>
        private bool _inText;

        /// <summary>Where a note goes: on every selected subtitle, around the selected words, or at the cursor.</summary>
        private NotePlace PlaceForNotes()
        {
            int a, b;
            if (!_inText || Selected.Count > 1) return NotePlace.Lines;
            return SelectionRange(out a, out b) ? NotePlace.Words : NotePlace.Cursor;
        }

        private void ShowNotePlace()
        {
            NotePlace place = PlaceForNotes();
            int n = Selected.Count;
            Get<TextBlock>("NotesHint").Text = place == NotePlace.Cursor ? "At the cursor" : place == NotePlace.Words ? "Around the selected words" : n == 1 ? "On the selected subtitle" : "On " + n + " selected subtitles";
            Get<Button>("AroundBtn").Content = place == NotePlace.Cursor ? MusicNotes[0] + " Around the line " + MusicNotes[0] : "Take the notes away";
        }

        private static bool IsNote(char c) { return MusicNotes.Any(n => n[0] == c); }

        /// <summary>The part of a text between its spaces and notes.</summary>
        private static void Inner(string s, ref int from, ref int to, bool notesToo)
        {
            while (from < to && (char.IsWhiteSpace(s[from]) || (notesToo && IsNote(s[from])))) from++;
            while (to > from && (char.IsWhiteSpace(s[to - 1]) || (notesToo && IsNote(s[to - 1])))) to--;
        }

        /// <summary>Puts a note before and after a part of a line, instead of the notes that are there. Null only takes them away. Returns the new end.</summary>
        internal static int SetNotes(RichLine r, int from, int to, string note, long durationMs)
        {
            string was = r.Plain;
            Inner(was, ref from, ref to, false);
            int a = from, b = to;
            Inner(was, ref a, ref b, true);
            if (a >= b) return to;
            // One side after the other. With both at once, no word would be where it was, and all of them would lose their times.
            foreach (RunFmt gone in r.Slice(b, to)) gone.T = "";
            if (note != null) r.Slice(a, b).Last().T += " " + note;
            r.Merge();
            r.Retime(was, durationMs);
            was = r.Plain;
            foreach (RunFmt gone in r.Slice(from, a)) gone.T = "";
            // What was in front is empty now, so the text starts where that was.
            if (note != null) { RunFmt first = r.Slice(from, from + b - a)[0]; first.T = note + " " + first.T; }
            r.Merge();
            r.Retime(was, durationMs);
            return from + (b - a) + (note != null ? 2 * note.Length + 2 : 0);
        }

        private static bool HasNotes(string s, string note)
        {
            string t = s.Trim();
            return t.Length > 2 && t.StartsWith(note, StringComparison.Ordinal) && t.EndsWith(note, StringComparison.Ordinal);
        }

        /// <summary>One click on a note. The same note a second time takes it away again.</summary>
        private void ClickNote(string note)
        {
            if (Current == null) return;
            switch (PlaceForNotes())
            {
                case NotePlace.Lines: NotesOnLines(note); break;
                case NotePlace.Words: NotesOnWords(note); break;
                default:
                    if (IsRichShown) Insert(note);
                    else { Code.SelectedText = note; Code.CaretIndex += note.Length; }
                    break;
            }
            ShowNotePlace();
        }

        private void NotesOnLines(string note)
        {
            List<SubLine> lines = Selected.Where(l => Util.StripTags(l.Text).Trim().Length > 0).ToList();
            if (note != null && lines.Count > 0 && lines.All(l => HasNotes(Util.StripTags(l.Text), note))) note = null;
            int skipped = 0;
            foreach (SubLine l in lines)
            {
                RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                if (r.Advanced) { skipped++; continue; }
                SetNotes(r, 0, r.Plain.Length, note, l.Duration);
                l.Text = r.ToAss(l.StyleObject, l.Duration);
            }
            LoadEditor();
            Commit(null);
            int done = lines.Count - skipped;
            Status((note == null ? "Notes taken from " : note + " on ") + done + (done == 1 ? " subtitle." : " subtitles.") + (skipped > 0 ? " " + skipped + (skipped == 1 ? " line uses" : " lines use") + " codes the buttons can't change." : ""));
        }

        private void NotesOnWords(string note)
        {
            int a, b;
            if (_rich == null || _rich.Advanced || !SelectionRange(out a, out b)) return;
            string s = _rich.Plain;
            b = Math.Min(b, s.Length);
            Inner(s, ref a, ref b, false);
            // Notes right outside the selected words belong to them.
            int left = a, right = b;
            while (left > 0 && s[left - 1] == ' ') left--;
            while (right < s.Length && s[right] == ' ') right++;
            if (left > 0 && right < s.Length && IsNote(s[left - 1]) && IsNote(s[right])) { a = left - 1; b = right + 1; }
            if (a >= b) return;
            if (note != null && HasNotes(s.Substring(a, b - a), note)) note = null;
            int end = SetNotes(_rich, a, b, note, Current.Duration);
            Current.Text = _rich.ToAss(Current.StyleObject, Current.Duration);
            LoadEditor();
            _loading = true;
            Rich.Selection.Select(PointerAt(a), PointerAt(end));
            _loading = false;
            Commit(null);
        }
        private RunFmt LookAt(int offset)
        {
            int p = 0;
            foreach (RunFmt r in _rich.Runs)
            {
                p += r.T.Length;
                if (p > offset || (p == offset && r == _rich.Runs[_rich.Runs.Count - 1])) return r;
            }
            return _rich.Runs.Count > 0 ? _rich.Runs[0] : new RunFmt();
        }

        private bool SelectionRange(out int from, out int to)
        {
            from = to = 0;
            if (Selected.Count != 1 || !IsRichShown || Rich.Selection.IsEmpty) return false;
            from = OffsetOf(Rich.Selection.Start);
            to = OffsetOf(Rich.Selection.End);
            return to > from;
        }

        private bool IsRichShown { get { return Rich.Visibility == Visibility.Visible; } }

        private RunFmt FirstRun()
        {
            if (_rich == null) return new RunFmt();
            int a, b;
            if (SelectionRange(out a, out b)) return LookAt(a);
            return IsRichShown && Rich.IsKeyboardFocusWithin ? LookAt(Math.Max(0, OffsetOf(Rich.CaretPosition) - 1)) : LookAt(0);
        }

        private void ShowFormatState()
        {
            ShowColorAll();
            if (_rich == null || Current == null) return;
            bool was = _loading;
            _loading = true;
            RunFmt r = FirstRun();
            SubStyle st = Current.StyleObject;
            BoldBtn.IsChecked = r.B ?? st.Bold;
            ItalicBtn.IsChecked = r.I ?? st.Italic;
            UnderlineBtn.IsChecked = r.U ?? st.Underline;
            ShowCaps();
            TextSwatch.Background = Ui.Brush(Util.Solid(r.Text ?? st.Primary));
            EdgeSwatch.Background = st.Edge == EdgeType.None ? Brushes.Transparent : Ui.Brush(r.Edge ?? st.EdgeColor);
            BoxSwatch.Background = st.HasBox ? Ui.Brush(r.Box ?? st.BoxColor) : Brushes.Transparent;
            string font = Ui.YouTubeFont(r.Font ?? st.Font);
            FontBox.SelectedItem = FontBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == font);
            StyleWindow.SetSize(SizeBox, (r.Size ?? st.Size) / _doc.BaseStyle.Size * 100);
            _loading = was;
        }

        // ------------------------------------------------------------------ Editing

        /// <summary>Applies a change to every selected line, then reloads the editor without losing the text selection.</summary>
        /// <param name="goal">Other lines than the selected ones, or null. They start again from what they were, so a color can be dragged around.</param>
        private void EditLines(string kind, Action<RichLine, SubStyle> act, ColorGoal goal = null)
        {
            if (Current == null) return;
            int a = 0, b = 0;
            bool keep = SelectionRange(out a, out b);
            if (!keep && IsRichShown) a = b = OffsetOf(Rich.CaretPosition);
            int skipped = 0;
            // After an undo there are new lines in the place of the old ones.
            if (goal != null && goal.All && !goal.Lines.All(_doc.Lines.Contains)) goal = null;
            foreach (SubLine l in goal != null && goal.All ? goal.Lines : Selected)
            {
                SubStyle st = l.StyleObject;
                RichLine r = RichLine.Parse(goal != null && goal.All ? goal.Before[l] : l.Text, st, l.Duration);
                if (r.Advanced) { skipped++; continue; }
                act(r, st);
                l.Text = r.ToAss(st, l.Duration);
            }
            LoadEditor();
            if (IsRichShown)
            {
                _loading = true;
                Rich.Selection.Select(PointerAt(a), PointerAt(b));
                _loading = false;
                ShowFormatState();
            }
            Commit(kind);
            if (skipped > 0) Status(skipped + (skipped == 1 ? " line uses" : " lines use") + " codes the buttons can't change. Edit those in the code box.");
        }

        private void EditRuns(string kind, Action<RunFmt, SubStyle> act, ColorGoal goal = null)
        {
            int a, b;
            bool part = SelectionRange(out a, out b);
            if (goal != null && goal.All) part = false;
            EditLines(kind, (r, st) => { foreach (RunFmt run in part ? r.Slice(a, b) : r.Runs) act(run, st); }, goal);
        }

        private void ColorLetters(Func<double, Color> color, string kind = null)
        {
            int a, b;
            bool part = SelectionRange(out a, out b);
            EditLines(kind, (r, st) => r.ColorLetters(part ? a : 0, part ? b : r.Plain.Length, color));
        }

        private void SetEdgeColor(Color c, ColorGoal goal)
        {
            foreach (SubLine l in goal.Lines.Where(l => l.StyleObject.Edge == EdgeType.None).ToList())
            {
                ChangeStyle(l, _doc.Variant(l.StyleObject, EdgeType.Glow, l.StyleObject.HasBox));
                goal.Before[l] = l.Text;
            }
            EditRuns("edgecolor", (r, st) => r.Edge = c == st.EdgeColor ? (Color?)null : c, goal);
            TellColored(goal);
        }

        private void SetBoxColor(Color c, ColorGoal goal)
        {
            foreach (SubLine l in goal.Lines.Where(l => !l.StyleObject.HasBox).ToList())
            {
                ChangeStyle(l, _doc.Variant(l.StyleObject, l.StyleObject.Edge, true));
                goal.Before[l] = l.Text;
            }
            EditRuns("boxcolor", (r, st) => r.Box = c == st.Outline ? (Color?)null : c, goal);
            TellColored(goal);
        }

        private void Toggle(char what)
        {
            if (Current == null) return;
            RunFmt f = FirstRun();
            SubStyle cs = Current.StyleObject;
            bool on = !(what == 'b' ? f.B ?? cs.Bold : what == 'i' ? f.I ?? cs.Italic : f.U ?? cs.Underline);
            EditRuns(null, (r, st) =>
            {
                if (what == 'b') r.B = on == st.Bold ? (bool?)null : on;
                else if (what == 'i') r.I = on == st.Italic ? (bool?)null : on;
                else r.U = on == st.Underline ? (bool?)null : on;
            });
        }

        private void SetAlign(int n)
        {
            EditLines(null, (r, st) => { r.Align = n == st.Alignment ? (int?)null : n; r.PosX = r.PosY = null; });
        }

        /// <summary>Codes for edge and box colors depend on the style, so they are rewritten when it changes.</summary>
        private void ChangeStyle(SubLine l, SubStyle to)
        {
            RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            if (Presets.Of(to) != Presets.Of(l.StyleObject)) Presets.TakeOff(r, l.StyleObject);
            l.Style = to.Name;
            if (!r.Advanced) l.Text = r.ToAss(to, l.Duration);
        }

        private void SetLook(EdgeType? edge, bool? box)
        {
            foreach (SubLine l in Selected)
            {
                SubStyle st = l.StyleObject;
                ChangeStyle(l, _doc.Variant(st, edge ?? st.Edge, box ?? st.HasBox));
            }
            _doc.DropUnusedVariants();
            LoadEditor();
            Commit(null);
        }

        private void SetTimes(SubLine l, long start, long end, string kind)
        {
            RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            long oldStart = l.Start, oldLength = l.Duration;
            l.Start = start;
            l.End = Math.Max(end, start + 10);
            RewriteWords(l, r, oldStart, oldLength);
            SortLines();
            LoadEditor();
            Commit(kind);
        }

        /// <summary>Updates the word times after a line got new times. A line that moved as a whole takes its words along. Otherwise they stay with the voice.</summary>
        internal static void RewriteWords(SubLine l, RichLine r, long oldStart, long oldLength)
        {
            if (r.Advanced || (r.Karaoke == KaraokeMode.None && r.Words == null)) return;
            if (l.Duration != oldLength) r.ShiftWords(l.Start - oldStart);
            l.Text = r.ToAss(l.StyleObject, l.Duration);
        }

        private static bool UsesUnsung(KaraokeMode m) { return m == KaraokeMode.Highlight || m == KaraokeMode.Glitch; }

        /// <summary>Gives the selected lines the "Color Crew" look, in the color of one person.</summary>
        private void ApplyCrew(CrewPerson who)
        {
            if (Current == null) return;
            ColorGoal goal = WhereColorGoes();
            List<SubLine> lines = goal.Lines;
            // This color belongs to somebody else already: then the line is theirs, and the app only heard it wrong.
            string other = HasPerson(Current) ? OwnerOf(who, Current.Actor) : null;
            if (other != null)
            {
                goal.All = false;
                lines = goal.Lines = Selected;
                foreach (SubLine l in lines.Where(HasPerson)) l.Actor = other;
            }
            int skipped = CrewFor(lines, who, goal.All);
            _doc.DropUnusedVariants();
            LoadEditor();
            Commit(null);
            ShowLine(Current);
            string note = skipped > 0 ? " " + skipped + (skipped == 1 ? " line uses" : " lines use") + " codes the buttons can't change." : "";
            if (note.Length == 0 && _rich != null && _rich.Karaoke != KaraokeMode.None && _rich.Words == null)
                note = " Word times are an even guess. Speech to text can time them to the voice.";
            if (note.Length == 0 && other != null) note = " " + (lines.Count == 1 ? "This one belongs" : "These belong") + " to " + other + " now. To swap the colors of two people, hold Shift and click.";
            Status(CrewPreset.Name + ", " + who.Name + (lines.Count > 1 ? ", on " + (lines.Count - skipped) + " lines" + (goal.All && HasPerson(lines[0]) ? " of " + lines[0].Actor : "") + "." : ".") + note);
        }

        /// <summary>The gallery takes the place of the list, so the video stays in sight to see what a preset does.</summary>
        private void ShowPresets(bool on)
        {
            if (on && IsFinding) ShowFind(false, false);
            Get<ToggleButton>("PresetsBtn").IsChecked = on;
            Get<Border>("PresetHost").Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) _presets.Show(Selected.Count, Current == null ? null : Presets.Of(Current.StyleObject));
            else if (Current != null) List.ScrollIntoView(Current);
        }

        /// <summary>Saves the look of the selected subtitle for all files.</summary>
        private void SavePreset()
        {
            if (Current == null) { Status("Select a subtitle first."); return; }
            if (_rich == null || _rich.Advanced) { Dialog.Show(this, "This look can't be saved", "This subtitle uses codes the buttons can't show. Choose a subtitle without those.", "OK"); return; }
            string name = Question.Ask(this, "Save this look", "It keeps the colors, the font and the effects of the selected subtitle. What should it be called?", Presets.FreeName(), "Save", Presets.Problem);
            if (name == null) return;
            Preset p = Presets.FromLine(Current, name);
            if (Presets.Mine.Any(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase))
                && Dialog.Show(this, "Replace \"" + p.Name + "\"?", "You already have a preset with this name. Subtitles that use it stay as they are.", "Replace", "Cancel") != 0) return;
            ChangeMine(() => Presets.Add(p), "Saved \"" + p.Name + "\". You find it under My presets in all your videos.");
        }

        private void RemovePreset(Preset p)
        {
            if (Dialog.Show(this, "Delete \"" + p.Name + "\"?", "It goes away from My presets. Subtitles that use it stay as they are.", "Delete", "Cancel") == 0)
                ChangeMine(() => Presets.Remove(p), "Deleted \"" + p.Name + "\".");
        }

        private void ChangeMine(Action change, string done)
        {
            try { change(); }
            catch (Exception ex) { Dialog.Show(this, "That didn't work", "Your presets couldn't be saved.\n\n" + ex.Message, "OK"); return; }
            _presets.ReadMine();
            _presets.Show(Selected.Count, Current == null ? null : Presets.Of(Current.StyleObject));
            Status(done);
        }

        private void ApplyPreset(Preset p)
        {
            if (Current == null) { Status("Select a subtitle first."); return; }
            List<SubLine> lines = Selected;
            int skipped = Presets.Apply(_doc, lines, p);
            Badges.Preset(p.Name);
            _doc.DropUnusedVariants();
            LoadEditor();
            Commit(null);
            ShowLine(Current);
            string note = skipped > 0 ? " " + skipped + (skipped == 1 ? " line uses" : " lines use") + " codes the buttons can't change." : "";
            if (note.Length == 0 && p.Words != KaraokeMode.None && _rich != null && _rich.Words == null) note = " Word times are an even guess. Speech to text can time them to the voice.";
            Status(p.Name + (lines.Count > 1 ? ", on " + (lines.Count - skipped) + " lines." : ".") + note);
        }

        /// <summary>Everybody with the color of the selected line gets the new color, and the other way around. For when the app picked the wrong colors.</summary>
        private void SwapPeople(CrewPerson to)
        {
            CrewPerson from = Current == null ? null : CrewPreset.PersonOf(Current.StyleObject);
            if (from == null) { Status("Select a line that already has one of these colors first."); return; }
            if (from == to) return;
            List<SubLine> one = _doc.Lines.Where(l => CrewPreset.PersonOf(l.StyleObject) == from).ToList(), two = _doc.Lines.Where(l => CrewPreset.PersonOf(l.StyleObject) == to).ToList();
            CrewPreset.Apply(_doc, one, to, null);
            CrewPreset.Apply(_doc, two, from, null);
            _doc.DropUnusedVariants();
            LoadEditor();
            Commit(null);
            Status(one.Count + (one.Count == 1 ? " line is " : " lines are ") + to.Name + " now" + (two.Count > 0 ? ", and " + two.Count + (two.Count == 1 ? " is " : " are ") + from.Name + "." : "."));
        }

        internal static void SetEffect(RichLine r, SubStyle st, KaraokeMode mode)
        {
            r.Karaoke = mode;
            if (UsesUnsung(mode) && CrewPreset.PersonOf(st) != null) r.Unsung = CrewPreset.Dark(st.Primary);
            // Yellow on yellow text (or as a yellow outline that is always there) would not be seen.
            Color normal = mode == KaraokeMode.GlowWord ? st.EdgeColor : st.Primary;
            if (mode != KaraokeMode.BoxWord && Math.Abs(normal.R - r.Sung.R) + Math.Abs(normal.G - r.Sung.G) + Math.Abs(normal.B - r.Sung.B) < 130) r.Sung = Ui.Hex("#FF2D95");
        }

        private void SetStartHere() { if (Current != null) { long t = Round(_pos); SetTimes(Current, t, Current.End > t ? Current.End : t + Math.Max(500, Current.Duration), null); } }
        private void SetEndHere() { if (Current != null) { long t = Math.Max(100, Round(_pos)); SetTimes(Current, Current.Start < t ? Current.Start : Math.Max(0, t - Math.Max(500, Current.Duration)), t, null); } }
        private static long Round(double ms) { return (long)Math.Round(ms / 10) * 10; }

        private void SortLines()
        {
            List<SubLine> want = _doc.Lines.OrderBy(l => l.Start).ToList();
            if (want.SequenceEqual(_doc.Lines)) return;
            _restoring = true;
            for (int i = 0; i < want.Count; i++)
            {
                int at = _doc.Lines.IndexOf(want[i]);
                if (at != i) _doc.Lines.Move(at, i);
            }
            _restoring = false;
            _doc.Renumber();
        }

        private void Select(IEnumerable<SubLine> lines)
        {
            _restoring = true;
            List.SelectedItems.Clear();
            foreach (SubLine l in lines) List.SelectedItems.Add(l);
            _restoring = false;
            if (Current != null) List.ScrollIntoView(Current);
            LoadEditor();
            Timeline.InvalidateVisual();
        }

        private void AddLine(double at)
        {
            long start = Round(at);
            // Next to an existing line, start where that one ends.
            SubLine under = _doc.Lines.LastOrDefault(l => l.Start <= start && l.End > start);
            if (under != null) start = under.End;
            SubLine next = _doc.Lines.Where(l => l.Start >= start).OrderBy(l => l.Start).FirstOrDefault();
            long end = start + AppSettings.NewLineMs;
            if (next != null && next.Start - start >= 500) end = Math.Min(end, next.Start);
            string style = Current != null ? Current.Style : _doc.BaseStyle.Name;
            SubLine n = _doc.Add(start, end, style, "");
            CrewPerson who = CrewPreset.PersonOf(n.StyleObject);
            if (who != null) CrewPreset.Apply(_doc, new[] { n }, who, _rich != null ? _rich.Karaoke : KaraokeMode.Highlight);
            else if (Presets.Of(n.StyleObject) != null) Presets.Apply(_doc, new[] { n }, Presets.Of(n.StyleObject));
            SortLines();
            _doc.Renumber();
            Select(new[] { n });
            Commit(null);
            Seek(start + 1);
            Timeline.Reveal(n);
            Dispatcher.BeginInvoke(new Action(FocusText), DispatcherPriority.Input);
        }

        private void Duplicate()
        {
            List<SubLine> copies = new List<SubLine>();
            foreach (SubLine l in Selected)
            {
                SubLine c = _doc.Add(l.End, l.End + l.Duration, l.Style, l.Text);
                c.Layer = l.Layer; c.Actor = l.Actor; c.Effect = l.Effect; c.MarginL = l.MarginL; c.MarginR = l.MarginR; c.MarginV = l.MarginV; c.IsComment = l.IsComment; c.Original = l.Original;
                copies.Add(c);
            }
            if (copies.Count == 0) return;
            SortLines();
            _doc.Renumber();
            Select(copies);
            Commit(null);
        }

        private void DeleteLines()
        {
            List<SubLine> gone = Selected;
            if (gone.Count == 0) return;
            int at = _doc.Lines.IndexOf(gone[0]);
            _restoring = true;
            foreach (SubLine l in gone) _doc.Lines.Remove(l);
            _restoring = false;
            _doc.Renumber();
            Select(_doc.Lines.Count == 0 ? new SubLine[0] : new[] { _doc.Lines[Math.Min(at, _doc.Lines.Count - 1)] });
            Commit(null);
            if (gone.Count > 1) Status(gone.Count + " lines deleted. Press Ctrl+Z to bring them back.");
        }

        private void EditStyles()
        {
            StyleWindow w = new StyleWindow(_doc, Current != null ? Current.Style : null) { Owner = this };
            if (w.ShowDialog() != true) return;
            ApplyStyles(w.Result, w.OriginalNames);
        }

        public void ApplyStyles(List<SubStyle> styles, Dictionary<SubStyle, string> originalNames)
        {
            Dictionary<string, SubStyle> renamed = originalNames.Where(k => k.Value != null).ToDictionary(k => k.Value, k => k.Key);
            List<KeyValuePair<SubLine, RichLine>> parsed = _doc.Lines.Select(l => new KeyValuePair<SubLine, RichLine>(l, RichLine.Parse(l.Text, l.StyleObject, l.Duration))).ToList();
            foreach (SubStyle s in styles) s.Auto = false;
            _doc.Styles = styles;
            foreach (KeyValuePair<SubLine, RichLine> kv in parsed)
            {
                SubStyle to;
                kv.Key.Style = renamed.TryGetValue(kv.Key.Style, out to) ? to.Name : _doc.BaseStyle.Name;
                if (!kv.Value.Advanced) kv.Key.Text = kv.Value.ToAss(kv.Key.StyleObject, kv.Key.Duration);
                kv.Key.RefreshLook();
            }
            LoadEditor();
            Commit(null);
        }

        // ------------------------------------------------------------------ History and documents

        /// <summary>Records a finished change for undo and refreshes everything that depends on the text. Quick repeats of one kind count as one step.</summary>
        private void Commit(string kind)
        {
            string now = _doc.ToAss();
            if (now == _last) return;
            bool merge = kind != null && kind == _lastKind && (DateTime.UtcNow - _lastCommit).TotalSeconds < 1.2 && _undo.Count > 0;
            if (!merge) _undo.Push(new Snapshot { Ass = _last, Index = _lastIndex });
            _redo.Clear();
            _last = now;
            _lastKind = kind;
            _lastIndex = List.SelectedIndex;
            _lastCommit = DateTime.UtcNow;
            Status("");
            Refresh();
            if (!_playing && Current != null && (_pos < Current.Start || _pos >= Current.End)) ShowLine(Current);
        }

        private void Refresh()
        {
            bool dirty = _last != _saved;
            string name = _path != null ? Path.GetFileName(_path) : _suggestedName ?? "Untitled";
            Title = (dirty ? "\u2022 " : "") + name + " - " + Setup.AppName;
            UndoBtn.IsEnabled = _undo.Count > 0;
            RedoBtn.IsEnabled = _redo.Count > 0;
            // An empty file has a lot of room for the big button.
            Get<FrameworkElement>("MagicHint").Visibility = OnlySampleLine ? Visibility.Visible : Visibility.Collapsed;
            ShowOriginals();
            ShowCheck();
            ShowSpelling();
            CountText.Text = _doc.Lines.Count + (_doc.Lines.Count == 1 ? " line" : " lines");
            double end = _doc.Lines.Count > 0 ? _doc.Lines.Max(l => l.End) + 5000 : 0;
            Timeline.Length = _videoLength > 0 ? Math.Max(_videoLength, end - 5000) : Math.Max(30000, end);
            _syncBar = true;
            SeekBar.Maximum = Timeline.Length;
            _syncBar = false;
            Timeline.InvalidateVisual();
            if (_overview != null) _overview.Refresh();
            ShowTime(_pos);
            _previewTimer.Stop();
            _previewTimer.Start();
            if (!_replacing) LookAgain(false);
        }

        /// <summary>The text from before a translation, in a column next to the new one.</summary>
        private void ShowOriginals()
        {
            bool has = _doc != null && _doc.HasOriginals, on = has && AppSettings.Get("sidebyside", "1") == "1";
            ToggleButton b = Get<ToggleButton>("OriginalBtn");
            b.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            b.IsChecked = on;
            Get<ToggleButton>("BothBtn").Visibility = b.Visibility;
            Get<ToggleButton>("BothBtn").IsChecked = has && _doc.Both;
            double room = Math.Max(100, List.ActualWidth - 44 - 84 - 84 - 92 - 16);
            Get<GridViewColumn>("OriginalColumn").Width = on ? room / 2 : 0;
            TextColumn.Width = on ? room / 2 : room;
        }

        private void Restore(Stack<Snapshot> from, Stack<Snapshot> to)
        {
            if (from.Count == 0) return;
            Snapshot s = from.Pop();
            _leaveNames = true;
            to.Push(new Snapshot { Ass = _last, Index = List.SelectedIndex });
            SetDoc(SubDoc.ParseAss(s.Ass), s.Index);
            _last = s.Ass;
            _lastKind = null;
            Refresh();
        }

        public void Undo() { Restore(_undo, _redo); }
        public void Redo() { Restore(_redo, _undo); }

        private void SetDoc(SubDoc d, int select)
        {
            _restoring = true;
            _doc = d;
            Timeline.Doc = d;
            Timeline.IsSelected = l => List.SelectedItems.Contains(l);
            List.ItemsSource = d.Lines;
            List.SelectedIndex = d.Lines.Count == 0 ? -1 : Math.Max(0, Math.Min(select, d.Lines.Count - 1));
            _lastIndex = List.SelectedIndex;
            _restoring = false;
            if (Current != null) List.ScrollIntoView(Current);
            LoadEditor();
        }

        private void LoadDoc(SubDoc d, string path, string suggested, string opened = null)
        {
            Pause();
            RememberVideo();
            // A video that was loaded before anything else is meant for the file that is opened now.
            bool fresh = _doc == null || (_fileKey == null && OnlySampleLine);
            _fileKey = opened;
            _path = path;
            HideStart();
            if (path != null) AppSettings.LastFile = path;
            _suggestedName = suggested;
            _undo.Clear();
            _redo.Clear();
            _codePreferred = false;
            SetDoc(d, 0);
            _last = _saved = d.ToAss();
            _lastKind = null;
            Refresh();
            if (Current != null) ShowLine(Current);
            if (opened != null) BringVideo(opened, fresh);
        }

        // ------------------------------------------------------------------ The video of each file

        private void RememberVideo()
        {
            string video = _mediaPath ?? _link;
            if (_fileKey != null && video != null) VideoMemory.Set(_fileKey, video, _resumeAt >= 0 ? _resumeAt : _pos);
            // The picture for the start page.
            if (_fileKey != null && _hasVideo && Media.HasVideo && _resumeAt < 0) ProjectInfo.Remember(_fileKey, Stage);
        }

        /// <summary>Loads the video that belongs to a file, at the place where the user left it.</summary>
        private void BringVideo(string file, bool fresh)
        {
            double at;
            string video = VideoMemory.Find(file, out at);
            if (video == null)
            {
                if (_mediaPath == null && _link == null) return;
                if (fresh) RememberVideo();
                // The video of the file before this one would be wrong here.
                else ForgetVideo();
                return;
            }
            if (TubeLink.IdOf(video) != null)
            {
                if (_link == null || TubeLink.IdOf(video) != TubeLink.IdOf(_link)) { _pos = at; LoadLink(video); }
                SubLine there = _doc.Lines.FirstOrDefault(l => l.Start <= at && at < l.End);
                if (there != null) Select(new[] { there });
                Seek(at);
                return;
            }
            if (!File.Exists(video))
            {
                ForgetVideo();
                Status("The video of this file isn't there anymore: " + video);
                return;
            }
            if (!string.Equals(video, _mediaPath, StringComparison.OrdinalIgnoreCase) || !_hasVideo) LoadVideo(video);
            if (at <= 0) return;
            SubLine line = _doc.Lines.FirstOrDefault(l => l.Start <= at && at < l.End);
            if (line != null) Select(new[] { line });
            _resumeAt = at;
            if (_hasVideo) Resume();
        }

        private void ForgetVideo()
        {
            StopCopy();
            StopSound();
            CloseVideo();
            _mediaPath = null;
            Get<ComboBox>("TrackBox").Visibility = Visibility.Collapsed;
            Refresh();
        }

        /// <summary>The end of a long video can only be reached when it is open.</summary>
        private void Resume()
        {
            double at = _resumeAt;
            _resumeAt = -1;
            if (at >= 0) Seek(at);
        }

        private bool ConfirmDiscard()
        {
            if (_last == _saved) return true;
            int r = Dialog.Show(this, "Save your subtitles?", "You have changes that aren't saved as an Advanced Sub Station Alpha file yet. That is the file you can open and edit again.", "Save", "Don't save", "Cancel");
            if (r == 0) return SaveAss();
            return r == 1;
        }

        private void NewFile()
        {
            if (ConfirmDiscard()) LoadDoc(NewDoc(), null, null);
        }

        private void OpenFile()
        {
            OpenFileDialog f = new OpenFileDialog
            {
                Title = Lang.T("Open subtitles"),
                Filter = "Subtitle files|*.ass;*.ssa;*.srt;*.vtt;*.sbv;*.ytt;*.srv3;*.ttml;*.dfxp;*.txt|Advanced Sub Station Alpha|*.ass;*.ssa|All files|*.*"
            };
            if (_path != null || Directory.Exists(AppSettings.SubtitleFolder)) f.InitialDirectory = SaveFolder();
            if (f.ShowDialog(this) == true) OpenAny(f.FileName);
        }

        private void OpenVideo()
        {
            OpenFileDialog f = new OpenFileDialog { Title = Lang.T("Load video"), Filter = MediaFilter };
            if (f.ShowDialog(this) == true) LoadVideo(f.FileName);
        }

        // ------------------------------------------------------------------ Settings

        private void OpenSettings()
        {
            SettingsWindow w = new SettingsWindow { Owner = this };
            w.ShowDialog();
            if (AppSettings.ShowSound != (Timeline.Sound != null || _reading != null)) ReadSound();
            if (w.Then == SettingsWindow.Next.Update) Update();
            else if (w.Then == SettingsWindow.Next.Tour) StartTour();
            else if (w.Then == SettingsWindow.Next.Restart) StartAgain();
            else if (w.Then == SettingsWindow.Next.Move) MoveApp(w.MoveTo);
            else if (w.Then == SettingsWindow.Next.Uninstall && ConfirmDiscard())
            {
                Process.Start(new ProcessStartInfo(Setup.Self, "/uninstall") { UseShellExecute = false });
                _saved = _last;
                Close();
            }
        }

        /// <summary>Installs the app in another folder and goes on there. The new copy deletes this one.</summary>
        private void MoveApp(string folder)
        {
            if (!ConfirmDiscard()) return;
            string old = Setup.Dir;
            try { Setup.Install(Setup.Self, folder, false); }
            catch (Exception ex) { Dialog.Show(this, "The app couldn't be moved", "It still works from its old folder.\n\n" + ex.Message, "OK"); return; }
            string file = Setup.MovedPath(_path, old, folder);
            Process.Start(new ProcessStartInfo(Setup.Exe, (file != null ? "\"" + file + "\" " : "") + "/moved-from \"" + old + "\"") { UseShellExecute = false });
            _saved = _last;
            Close();
        }

        /// <summary>An empty file with one line to start from, in the look chosen in the settings.</summary>
        private static SubDoc NewDoc()
        {
            SubDoc d = SubDoc.CreateNew();
            if (AppSettings.NewIsCrew) CrewPreset.Apply(d, d.Lines, CrewPreset.People[0], null);
            return d;
        }

        // ------------------------------------------------------------------ Updates

        private Version _newVersion;

        /// <summary>The version only fits in a wide window. The green color says it too.</summary>
        private void ShowUpdateText()
        {
            TextBlock t = Get<TextBlock>("UpdateText");
            t.Text = _newVersion != null && ActualWidth >= 1420 ? "Update to " + _newVersion : "Update";
            t.Visibility = Lang.Code == "en" || ActualWidth >= 1420 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowUpdate(UpdateInfo u)
        {
            Button b = Get<Button>("UpdateBtn");
            _newVersion = u.Version;
            ShowUpdateText();
            AutomationProperties.SetName(b, "Update to " + u.Version);
            b.ToolTip = "A new version is ready";
            b.Foreground = Ui.Brush(Ui.Hex(Look.IsLight ? "#1B7F37" : "#7CFF7C"));
            b.FontWeight = FontWeights.SemiBold;
        }

        private void Update()
        {
            UpdateInfo u;
            Mouse.OverrideCursor = Cursors.Wait;
            try { u = Updates.Find(); }
            catch (Exception ex) { Mouse.OverrideCursor = null; Dialog.Show(this, "Couldn't look for updates", ex.Message, "OK"); return; }
            finally { Mouse.OverrideCursor = null; }
            if (u == null) { Dialog.Show(this, "You have the newest version", Setup.AppName + " " + Setup.Version + " is up to date.", "OK"); return; }
            ShowUpdate(u);
            string news = u.Notes.Count > 0 ? "\n\nNew:\n" + string.Join("\n", u.Notes.Select(n => "\u2022 " + n)) : "";
            if (Dialog.Show(this, "Version " + u.Version + " is ready", "You have version " + Setup.Version + ". The app closes for a moment and opens again with your file." + news, "Update now", "Later") != 0) return;
            HideCard();
            InstallUpdate(u);
        }

        // ------------------------------------------------------------------ Speech to text

        /// <summary>True while the file still only holds the sample line a new file starts with.</summary>
        private bool OnlySampleLine { get { return _doc.Lines.Count == 0 || (_doc.Lines.Count == 1 && Util.StripTags(_doc.Lines[0].Text) == "Write your subtitle here"); } }

        private void SpeechToText()
        {
            Pause();
            List<SubLine> own = OnlySampleLine ? new List<SubLine>() : _doc.Lines.Where(l => !l.IsComment && Util.StripTags(l.Text).Trim().Length > 0 && l.End > l.Start).ToList();
            List<SpokenSegment> match = own.Select(ToSegment).ToList();
            SpeechWindow w = new SpeechWindow(_mediaPath, match, !OnlySampleLine) { Owner = this, Length = _videoLength / 1000 };
            if (w.ShowDialog() != true) return;
            if (_mediaPath == null && _link == null) LoadVideo(w.Options.Media);
            ApplySpeech(w.Result, w.Options, own);
            Status(StatusText.Text + " It took " + WorkClock.Clock(w.Took) + ".");
        }

        // ------------------------------------------------------------------ Translating

        private void Translate()
        {
            Pause();
            List<SubLine> all = _doc.Lines.Where(l => !l.IsComment && Util.StripTags(l.Text).Any(char.IsLetter)).ToList(), some = Selected.Where(all.Contains).ToList();
            if (OnlySampleLine || all.Count == 0) { Dialog.Show(this, "Nothing to translate yet", "Write some subtitles first, or let Speech to text do it.", "OK"); return; }
            // One selected line is just where the user happens to be. Several were picked for a reason.
            TranslateWindow w = new TranslateWindow(all, some.Count > 1 && some.Count < all.Count ? some : null) { Owner = this };
            w.BeforeStart = () => !w.NewFile || ConfirmDiscard();
            if (w.ShowDialog() == true) ApplyTranslation(w.Answers, w.Target, w.OnlySelected ? some : all, w.NewFile);
            else if (w.WantsAll) TranslateToAll();
        }

        /// <summary>Writes the translation into the lines, which is one undo step, or into a new file with the same video.</summary>
        public void ApplyTranslation(List<string> answers, string language, List<SubLine> lines, bool newFile)
        {
            string name = Translation.NameOf(language);
            if (newFile)
            {
                List<int> at = lines.Select(l => _doc.Lines.IndexOf(l)).ToList();
                string title = DefaultName, old = Translation.Languages.Select(l => " (" + l.Substring(l.IndexOf(' ') + 1) + ")").FirstOrDefault(title.EndsWith);
                if (old != null) title = title.Substring(0, title.Length - old.Length);
                LoadDoc(SubDoc.ParseAss(_doc.ToAss()), null, title + " (" + name + ")");
                lines = at.Select(i => _doc.Lines[i]).ToList();
            }
            Translation t = new Translation(lines);
            foreach (SubLine l in lines) l.Original = RichLine.Parse(l.Text, l.StyleObject, l.Duration).Plain;
            t.Apply(answers, language);
            if (newFile) _doc.Language = language;
            LoadEditor();
            Commit(null);
            if (Current != null) ShowLine(Current);
            Status("Translated " + t.Count + (t.Count == 1 ? " subtitle" : " subtitles") + " to " + name + "." + (newFile ? " This is a new file, so save it. The other one stays as it was." : "") +
                (t.Skipped > 0 ? " " + t.Skipped + (t.Skipped == 1 ? " line uses" : " lines use") + " codes the buttons can't change." : ""));
        }

        private static SpokenSegment ToSegment(SubLine l)
        {
            RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            SpokenSegment s = new SpokenSegment { Start = l.Start, End = l.End, Text = r.Plain };
            List<System.Text.RegularExpressions.Match> words = RichLine.WordMatches(r.Plain);
            if (r.Words != null && r.Words.Count == words.Count)
                s.Words = r.Words.Select((w, i) => new SpokenWord { Text = words[i].Value, Start = l.Start + w.Start * 10, End = l.Start + w.End * 10 }).ToList();
            return s;
        }

        /// <summary>Puts a dash in front of a subtitle or takes it away. Returns false for lines with codes of their own.</summary>
        private static bool SetDash(SubLine l, bool on)
        {
            RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            if (r.Advanced) return false;
            if (RichLine.HasDash(r.Plain) == on) return true;
            r.SetDash(on, l.Duration);
            l.Text = r.ToAss(l.StyleObject, l.Duration);
            return true;
        }

        /// <summary>
        /// The dash button. When the selected subtitles belong to different people, only the first one of each turn gets a dash.
        /// Otherwise all of them do. When they have their dashes already, those go away.
        /// </summary>
        private void ToggleDashes()
        {
            if (Current == null) return;
            List<SubLine> lines = Selected.Where(l => Util.StripTags(l.Text).Trim().Length > 0).OrderBy(l => l.Start).ToList();
            if (lines.Count == 0) return;
            Func<SubLine, int> person = l => Array.IndexOf(CrewPreset.People, CrewPreset.PersonOf(l.StyleObject));
            List<bool> want = lines.Select(l => true).ToList();
            if (lines.Select(person).Where(p => p >= 0).Distinct().Count() > 1)
            {
                // Who was talking right before the first selected subtitle also counts.
                SubLine before = _doc.Lines.Where(l => !l.IsComment && l.Start < lines[0].Start && !lines.Contains(l)).OrderBy(l => l.Start).LastOrDefault();
                want = RichLine.NewPerson(new[] { before == null ? -1 : person(before) }.Concat(lines.Select(person))).Skip(1).ToList();
            }
            bool done = lines.Select((l, i) => RichLine.HasDash(Util.StripTags(l.Text)) == want[i]).All(x => x);
            int skipped = lines.Where((l, i) => !SetDash(l, want[i] && !done)).Count(), n = want.Count(x => x);
            LoadEditor();
            Commit(null);
            Status((done ? "Dashes taken away." : n + (n == 1 ? " subtitle starts" : " subtitles start") + " with a dash." + (n < lines.Count ? " That is where another person starts talking." : ""))
                + (skipped > 0 ? " " + skipped + (skipped == 1 ? " line uses" : " lines use") + " codes the buttons can't change." : ""));
        }

        /// <summary>Puts the recognized speech into the file as normal, editable lines. The whole change is one undo step.</summary>
        public void ApplySpeech(SpeechResult result, SpeechOptions o, List<SubLine> own)
        {
            string message;
            List<SubLine> made = own;
            List<string> marks = null;
            if (o.Paint != null)
            {
                List<int> who = result.Segments.Select(s => s.Who).ToList();
                if (!o.Colors) NamePeople(_doc, own, who, result.Persons);
                message = o.Colors ? PaintPeople(_doc, own, who, o.Effect, result.Persons) : result.People < 2 ? "I hear one person." : "I hear " + result.People + " people.";
                if (o.Dashes && result.People > 1)
                {
                    // In the order of the video, because the list can be sorted differently while people talk at the same time.
                    List<int> order = Enumerable.Range(0, own.Count).OrderBy(i => own[i].Start).ToList();
                    List<bool> starts = RichLine.NewPerson(order.Select(i => who[i]));
                    for (int i = 0; i < order.Count; i++) SetDash(own[order[i]], starts[i]);
                    message += " " + starts.Count(x => x) + " subtitles start with a dash.";
                }
                _doc.DropUnusedVariants();
                LoadEditor();
            }
            else if (o.Match != null)
            {
                int timed = 0;
                for (int i = 0; i < own.Count; i++)
                {
                    SpokenSegment s = result.Segments[i];
                    SubLine l = own[i];
                    RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                    if (r.Advanced || !s.Timed) continue;
                    r.Words = s.Words.Select(w => new WordTime((int)Math.Round((w.Start - l.Start) / 10), (int)Math.Round((w.End - l.Start) / 10))).ToList();
                    r.TidyWords();
                    if (r.Karaoke == KaraokeMode.None) SetEffect(r, l.StyleObject, o.Effect);
                    l.Text = r.ToAss(l.StyleObject, l.Duration);
                    timed++;
                }
                LoadEditor();
                message = "Timed the words of " + timed + " of " + own.Count + (own.Count == 1 ? " line." : " lines.");
            }
            else
            {
                SubStyle st = Current != null ? Current.StyleObject : _doc.BaseStyle;
                CrewPerson who = CrewPreset.PersonOf(st) ?? (o.Crew ? CrewPreset.People[0] : null);
                if (who != null) st = CrewPreset.StyleFor(_doc, who);
                List<SpokenLine> spoken = SpeechJob.MakeLines(result.Segments, o.MaxChars, who != null || o.Song || (result.People > 0 && o.Colors) ? CrewPreset.StayMs : 250, o.Colors);
                if (o.Song) spoken = SpeechJob.JoinShort(spoken, o.MaxChars + 6);
                Dictionary<SpokenLine, bool> starts = new Dictionary<SpokenLine, bool>();
                if (o.Dashes && result.People > 1)
                {
                    List<SpokenLine> order = spoken.OrderBy(s => s.Start).ToList();
                    List<bool> person = RichLine.NewPerson(order.Select(s => s.Who));
                    for (int i = 0; i < order.Count; i++) starts[order[i]] = person[i];
                }
                marks = spoken.Select(s => s.Marks).ToList();
                List<SubLine> added = made = new List<SubLine>();
                _restoring = true;
                if (o.Replace || OnlySampleLine) _doc.Lines.Clear();
                foreach (SpokenLine s in spoken)
                {
                    RichLine r = new RichLine { Words = s.Words };
                    r.Runs.Add(new RunFmt { T = Util.SafeText(s.Text) });
                    r.TidyWords();
                    bool dash;
                    if (starts.TryGetValue(s, out dash)) r.SetDash(dash, s.End - s.Start);
                    SetEffect(r, st, o.Effect);
                    added.Add(_doc.Add(s.Start, s.End, st.Name, r.ToAss(st, s.End - s.Start)));
                }
                string people = "";
                if (result.People > 0 && o.Colors) people = PaintPeople(_doc, added, spoken.Select(s => s.Who).ToList(), o.Effect, result.Persons);
                else if (who != null) CrewPreset.Apply(_doc, added, who, o.Effect);
                else if (Presets.Of(st) != null) Presets.Apply(_doc, added, Presets.Of(st), o.Effect != KaraokeMode.None ? o.Effect : (KaraokeMode?)null);
                if (result.People > 0 && !o.Colors) NamePeople(_doc, added, spoken.Select(s => s.Who).ToList(), result.Persons);
                if (result.People > 0 && !o.Colors) people = result.People < 2 ? "I hear one person." : "I hear " + result.People + " people, and put a - where another one starts.";
                _doc.DropUnusedVariants();
                _restoring = false;
                SortLines();
                _doc.Renumber();
                Select(added.Take(1));
                if (o.Replace || own.Count == 0) _doc.Language = result.Language;
                message = "Wrote " + added.Count + (added.Count == 1 ? " line" : " lines") + " from the speech (" + SpeechTools.LanguageName(result.Language) + "). " + (people.Length > 0 ? people : who != null ? "They are all " + who.Name + " now. Select the lines of another person and click their color." : "Check the words, then press play.");
            }
            if (marks != null) for (int i = 0; i < marks.Count && i < made.Count; i++) made[i].Unsure = marks[i];
            if (o.Song)
            {
                message = FinishSong(made, o);
                if (made != null && made.Count > 0) Badges.Add("songs");
                _doc.DropUnusedVariants();
                LoadEditor();
            }
            Commit(null);
            if (Current != null) ShowLine(Current);
            Status(message + (result.Note.Length > 0 ? " " + result.Note : ""));
        }

        public void OpenAny(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (MediaFiles.IsMedia(ext)) { LoadVideo(path); return; }
            if (!ConfirmDiscard()) return;
            Status("");
            try
            {
                SubDoc d;
                bool ass = ext == ".ass" || ext == ".ssa";
                if (ass) d = SubDoc.ParseAss(ReadText(path));
                else if (ext == ".ytt" || ext == ".srv3" || ext == ".ttml" || ext == ".dfxp" || ext == ".xml") d = SubDoc.ParseAss(YouTubeConverter.ToAss(path));
                else if (ext == ".srt" || ext == ".vtt" || ext == ".sbv") d = SubDoc.ParseTimedText(ReadText(path));
                else if (ext == ".txt") d = SubDoc.ParsePlainText(ReadText(path));
                else { Dialog.Show(this, "Can't open this file", "Open a video, a sound file, or subtitles as .ass, .srt, .vtt, .sbv, .ytt or .txt.", "OK"); return; }
                LoadDoc(d, ext == ".ass" ? path : null, Path.GetFileNameWithoutExtension(path), path);
                if (StatusText.Text.Length == 0) Status("Opened " + Path.GetFileName(path) + (_mediaPath != null ? " with its video." : ""));
            }
            catch (Exception ex) { Dialog.Show(this, "Can't open this file", Path.GetFileName(path) + " couldn't be read.\n\n" + ex.Message, "OK"); }
        }

        private static string ReadText(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            try
            {
                using (StreamReader r = new StreamReader(new MemoryStream(data), new UTF8Encoding(false, true), true)) return r.ReadToEnd();
            }
            catch (DecoderFallbackException) { return Encoding.Default.GetString(data); }
        }

        private void Save()
        {
            if (FormatBox.SelectedIndex == 1) ExportYouTube();
            else if (FormatBox.SelectedIndex == 2) ExportSrt();
            else SaveAss();
        }

        private string DefaultName { get { return _path != null ? Path.GetFileNameWithoutExtension(_path) : _suggestedName ?? "My subtitles"; } }

        /// <summary>Next to the file that is open, and for a new one in the folder for subtitles.</summary>
        private string SaveFolder()
        {
            string dir = _path != null ? Path.GetDirectoryName(_path) : AppSettings.SubtitleFolder;
            try { Directory.CreateDirectory(dir); }
            // For example a drive that isn't plugged in. Windows then starts in Documents.
            catch (Exception) { return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); }
            return dir;
        }

        private string AskPath(string title, string filter, string ext)
        {
            SaveFileDialog f = new SaveFileDialog { Title = Lang.T(title), Filter = filter, DefaultExt = ext, AddExtension = true, FileName = DefaultName + ext };
            f.InitialDirectory = SaveFolder();
            return f.ShowDialog(this) == true ? f.FileName : null;
        }

        private bool SaveAss()
        {
            string p = _path ?? AskPath("Save subtitles", "Advanced Sub Station Alpha|*.ass", ".ass");
            if (p == null) return false;
            try
            {
                File.WriteAllText(p, _last, new UTF8Encoding(true));
                _path = _fileKey = p;
                RememberVideo();
                AppSettings.LastFile = p;
                _saved = _last;
                Refresh();
                Status("Saved " + p);
                CountSaved(p);
                return true;
            }
            catch (Exception ex) { Dialog.Show(this, "Couldn't save", ex.Message, "OK"); return false; }
        }

        /// <summary>Counts the lines that reach an exported file, and tells about the ones that don't. Zero means there is nothing to export.</summary>
        private int CountUsable(out string note)
        {
            int usable = _doc.Lines.Count(l => !l.IsComment && l.End > l.Start && Util.StripTags(l.Text).Trim().Length > 0);
            int left = _doc.Lines.Count(l => !l.IsComment) - usable;
            note = left > 0 ? "\n\n" + left + (left == 1 ? " line has" : " lines have") + " no text or no length and " + (left == 1 ? "was" : "were") + " left out." : "";
            if (usable == 0) Dialog.Show(this, "Nothing to export yet", "Add at least one subtitle with text first.", "OK");
            return usable;
        }

        private void ExportSrt()
        {
            string note;
            int usable = CountUsable(out note);
            if (usable == 0) return;
            string p = AskPath("Export as SRT", "SubRip subtitles|*.srt", ".srt");
            if (p == null || !ExportSrtTo(p)) return;
            int r = Dialog.Show(this, "Your SRT file is ready", Path.GetFileName(p) + " has the text and times of " + usable + (usable == 1 ? " subtitle." : " subtitles.") + "\n\n" +
                (AppSettings.SrtColors ? "The colors of the text are in it too. VLC and some other players show them. If your program shows codes like <font>, export it again without the colors."
                                       : "An SRT file is plain text, so it has no effects. For colored subtitles on YouTube, export For YouTube.") + note, "Done", "Show file");
            if (r == 1) Process.Start("explorer.exe", "/select,\"" + p + "\"");
        }

        public bool ExportSrtTo(string path)
        {
            try
            {
                File.WriteAllText(path, _doc.ToSrt(AppSettings.SrtColors), new UTF8Encoding(true));
                Status("Exported " + path);
                return true;
            }
            catch (Exception ex) { Dialog.Show(this, "Export failed", "The SRT file couldn't be written.\n\n" + ex.Message, "OK"); return false; }
        }

        private void ExportYouTube()
        {
            string note;
            if (CountUsable(out note) == 0) return;
            string p = AskPath("Export for YouTube", "YouTube colored subtitles|*.ytt", ".ytt");
            if (p == null) return;
            if (!ExportTo(p)) return;
            int r = Dialog.Show(this, "Your YouTube file is ready", Path.GetFileName(p) + " was made with YTSubConverter 1.6.5.\n\n" +
                "1. In YouTube Studio, open Subtitles and pick your video.\n2. Click Add, then Upload file.\n3. Choose With timing and select this .ytt file.\n4. Click Publish.\n\n" +
                "Studio's own preview shows plain text. Your colors appear on the video itself. Don't edit the text in Studio, because that removes the colors." + note, "Done", "Show file");
            if (r == 1) Process.Start("explorer.exe", "/select,\"" + p + "\"");
        }

        public bool ExportTo(string path)
        {
            try
            {
                YouTubeConverter.Export(YouTubeConverter.Prepare(_doc, _doc.Lines), path);
                Status("Exported " + path);
                Badges.Add("youtube");
                return true;
            }
            catch (Exception ex) { Dialog.Show(this, "Export failed", "YTSubConverter couldn't convert these subtitles.\n\n" + ex.Message, "OK"); return false; }
        }

        /// <summary>The button for a YouTube link in the empty video, under the text. In a low one there is only room for the one next to the time.</summary>
        private void ShowLinkHint()
        {
            Get<Button>("LinkBtn2").Visibility = _hasVideo || _tube != null || _mediaPath != null || VideoArea.ActualHeight < 210 ? Visibility.Collapsed : Visibility.Visible;
        }

        // ------------------------------------------------------------------ Preview and playback

        private void WirePlayer()
        {
            _previewTimer.Tick += delegate { _previewTimer.Stop(); RunPreview(); };
            VideoArea.SizeChanged += delegate
            {
                ShowLinkHint();
                VideoArea.Clip = new RectangleGeometry(new Rect(0, 0, VideoArea.ActualWidth, VideoArea.ActualHeight), 6, 6);
                FitStage();
            };
            Get<Button>("PlayBtn").Click += delegate { PlayPause(); };
            Get<Button>("PlayLineBtn").Click += delegate { PlayLine(); };
            Get<Button>("BackBtn").Click += delegate { Seek(_pos - 1000); };
            Get<Button>("ForwardBtn").Click += delegate { Seek(_pos + 1000); };
            SeekBar.ValueChanged += delegate { if (!_syncBar) Seek(SeekBar.Value); };
            Preview.Clicked += delegate { PlayPause(); };
            Preview.CanDrag = StartDrag;
            Preview.DragStep += DragTo;
            Preview.DragDone += delegate { _dragOrigin = null; LoadEditor(); Commit(null); };
            WireFollow();
            Timeline.Seek += t => Seek(t);
            Timeline.AddAt += AddLine;
            Timeline.Picked += l =>
            {
                if (Current != l || Selected.Count != 1) Select(new[] { l });
                _inText = false;
                _timelineRich = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                _timelineStart = l.Start;
                _timelineLength = l.Duration;
                if (!_playing && (_pos < l.Start || _pos >= l.End)) ShowLine(l);
            };
            _overview = new OverviewView(Timeline);
            Get<Border>("OverviewHost").Child = _overview;
            Get<Button>("ZoomInBtn").Click += delegate { Timeline.Zoom(1.6); };
            Get<Button>("ZoomOutBtn").Click += delegate { Timeline.Zoom(1 / 1.6); };
            Get<Button>("ZoomAllBtn").Click += delegate { Timeline.ShowAll(); };
            Timeline.Toggled += l =>
            {
                _inText = false;
                if (List.SelectedItems.Contains(l)) List.SelectedItems.Remove(l); else List.SelectedItems.Add(l);
            };
            Timeline.GroupMoved += delegate
            {
                List<SubLine> moved = Selected;
                SortLines();
                _doc.Renumber();
                Select(moved);
                Commit(null);
                Status("Moved " + moved.Count + " subtitles.");
            };
            Timeline.Changing += l => ShowTimes();
            Timeline.ChangeDone += l =>
            {
                if (_timelineRich != null) RewriteWords(l, _timelineRich, _timelineStart, _timelineLength);
                SortLines();
                LoadEditor();
                Commit(null);
            };
            _stuck.Tick += delegate { LookIfStuck(); };
            Media.MediaOpened += delegate
            {
                // It was closed again before it was open.
                if (_mediaPath == null) return;
                // Without a length this can be a late message about the video before. LookIfStuck waits for the real one.
                if (!Media.NaturalDuration.HasTimeSpan && !_hasVideo) { _early = Math.Max(1, _early); _stuck.Start(); return; }
                VideoOpened();
            };
            _videoOpened = delegate
            {
                _early = 0;
                _hasVideo = true;
                if (!_playing) Media.Pause();
                Media.IsMuted = false;
                _videoLength = Media.NaturalDuration.HasTimeSpan ? Media.NaturalDuration.TimeSpan.TotalMilliseconds : 0;
                NoVideo.Visibility = Media.HasVideo ? Visibility.Collapsed : Visibility.Visible;
                Media.Position = TimeSpan.FromMilliseconds(_pos);
                FitStage();
                Refresh();
                Resume();
                Status(_playsCopy ? "This is a copy for the preview, because Windows can't play the video itself. Your own file isn't changed." : "Video loaded. Click it to play, or drag a subtitle to move it.");
                if (!_playsCopy && !Media.HasVideo && MediaFiles.Video.Contains(Path.GetExtension(_mediaPath).ToLowerInvariant())) LookForPicture(_mediaPath);
            };
            Media.MediaFailed += (o, e) =>
            {
                string path = _mediaPath;
                bool again = _playsCopy;
                CloseVideo();
                if (path == null) return;
                if (again && _copiedTwice) { ShowCopyProblem("This file can't be played", e.ErrorException.Message); return; }
                MakeCopy(path, again);
            };
            Get<Button>("CopyStopBtn").Click += delegate { StopCopy(); };
            Media.MediaEnded += delegate { Pause(); };
        }

        public void LoadVideo(string path)
        {
            if (TubeLink.IdOf(path) != null) { LoadLink(path); return; }
            Pause();
            CloseVideo();
            if (_path == null && _suggestedName == null) _suggestedName = Path.GetFileNameWithoutExtension(path);
            StopCopy();
            _mediaPath = path;
            _copiedTwice = false;
            _resumeAt = -1;
            RememberVideo();
            PlayFile(MediaCopy.Existing(path) ?? path);
            ShowTracks();
            ReadSound();
        }

        /// <summary>Draws the sound of the video on the timeline, while it is still being read.</summary>
        private void ReadSound()
        {
            StopSound();
            string path = _mediaPath;
            if (path == null || !AppSettings.ShowSound || !File.Exists(path)) return;
            SoundReader job = _reading = new SoundReader();
            Action<SoundWave> show = wave => Dispatcher.BeginInvoke(new Action(() => { if (_reading == job) ShowSound(wave); }));
            Task.Factory.StartNew(() => job.Read(path, show), TaskCreationOptions.LongRunning).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                Exception ex = t.Exception;
                // Another video was loaded in the meantime.
                if (_reading != job) return;
                _reading = null;
                ShowSound(ex == null ? t.Result : null);
            })));
        }

        private void ShowSound(SoundWave wave)
        {
            Timeline.Sound = wave;
            if (_overview != null) _overview.Refresh();
            SetTimelineHeight();
        }

        private void StopSound()
        {
            if (_reading != null) _reading.Cancel();
            _reading = null;
            ShowSound(null);
        }

        private void PlayFile(string file)
        {
            _playsCopy = file != _mediaPath;
            Media.Source = new Uri(file);
            // The player opens a file by playing it. It does that without sound, and MediaOpened pauses it again.
            // Pausing right away works for video, but a sound file then takes more than four seconds to open.
            Media.IsMuted = true;
            Media.Play();
            _waited = _openedAgain = _early = 0;
            _stuck.Start();
            Refresh();
        }

        private readonly DispatcherTimer _stuck = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        private int _waited, _openedAgain;
        /// <summary>More than 0 when there was a message that a video is open, but nothing is known about it yet.</summary>
        private int _early;
        private Action _videoOpened;
        private void VideoOpened() { _videoOpened(); }

        /// <summary>Now and then Windows knows everything about a file but never says that it is open. Then it is opened once more.</summary>
        private void LookIfStuck()
        {
            if (_early > 0 && !_hasVideo && _mediaPath != null && Media.Source != null)
            {
                // Some files never tell how long they are. After three seconds they are fine without.
                if (Media.NaturalDuration.HasTimeSpan || ++_early > 30) VideoOpened();
                return;
            }
            if (_hasVideo || _mediaPath == null || Media.Source == null || _openedAgain >= 3) { _stuck.Stop(); return; }
            _waited = Media.NaturalDuration.HasTimeSpan ? _waited + 1 : 0;
            if (_waited < (Media.HasVideo ? 20 : 4)) return;
            Uri file = Media.Source;
            _openedAgain++;
            _waited = 0;
            Media.Stop();
            Media.Close();
            Media.Source = null;
            Media.Source = file;
            Media.IsMuted = true;
            Media.Play();
        }

        /// <summary>Makes a copy that Windows can play, while the rest of the app keeps working.</summary>
        private void MakeCopy(string path, bool again)
        {
            StopCopy();
            MediaCopy job = _copying = new MediaCopy();
            _copiedTwice = again;
            ProgressBar bar = Get<ProgressBar>("CopyBar");
            Get<TextBlock>("CopyTitle").Text = "Getting this file ready";
            Get<TextBlock>("CopyText").Text = "Windows can't play it, so the app makes a copy for the preview. Your own file isn't changed, and you can go on working.";
            Get<Button>("CopyStopBtn").Content = "Cancel";
            bar.Visibility = Visibility.Visible;
            bar.IsIndeterminate = true;
            Get<FrameworkElement>("CopyPanel").Visibility = Visibility.Visible;
            job.Progress = p => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_copying != job) return;
                bar.IsIndeterminate = p < 0;
                if (p >= 0) bar.Value = p;
            }));
            Task.Factory.StartNew(() => job.Make(path, again), TaskCreationOptions.LongRunning).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                Exception ex = t.Exception == null ? null : t.Exception.GetBaseException();
                // Another video was loaded in the meantime, or it was cancelled.
                if (_copying != job) return;
                _copying = null;
                if (ex is NeedsHelper)
                {
                    ShowCopyProblem("This file can't be opened yet", ex.Message);
                    if (GetHelper()) MakeCopy(path, again);
                    return;
                }
                if (ex != null) { ShowCopyProblem("This file can't be opened", ex.Message); return; }
                Get<FrameworkElement>("CopyPanel").Visibility = Visibility.Collapsed;
                bar.IsIndeterminate = false;
                PlayFile(t.Result);
            })));
        }

        /// <summary>On a new PC: gets what is needed for videos that Windows can't play. Returns true when it is there.</summary>
        private bool GetHelper()
        {
            if (Dialog.Show(this, "This file needs some help", "Windows can't play this kind of file by itself. The app can get what it needs (" + SpeechTools.Size(NewPc.Download) + ", only once). Magic and Speech to text use the same.", "Get it", "Not now") != 0) return false;
            return new SetupWindow { Owner = this }.ShowDialog() == true;
        }

        /// <summary>The window for telling about a mistake.</summary>
        public void ReportBug()
        {
            Pause();
            BugWindow b = new BugWindow(false);
            if (IsVisible) b.Owner = this;
            b.ShowDialog();
        }

        private void TellIdea()
        {
            Pause();
            new BugWindow(true) { Owner = this }.ShowDialog();
        }

        /// <summary>Once after the update: the new look for somebody who has colors of their own.</summary>
        public void OfferLook()
        {
            if (Look.AskAboutStart() && Dialog.Show(this, "A new look", "ColorSubs has a calm new look, made for working. You have your own colors now. Do you want to try the new one? You can always change it in the settings.", "Try the new look", "Keep mine") == 0) Look.UseStart();
        }

        public void ShowNews()
        {
            Pause();
            new NewsWindow { Owner = this }.ShowDialog();
        }

        private void ShowCopyProblem(string title, string text)
        {
            Get<TextBlock>("CopyTitle").Text = title;
            Get<TextBlock>("CopyText").Text = text + "\nYour subtitles are fine.";
            Get<ProgressBar>("CopyBar").IsIndeterminate = false;
            Get<ProgressBar>("CopyBar").Visibility = Visibility.Collapsed;
            Get<Button>("CopyStopBtn").Content = "OK";
            Get<FrameworkElement>("CopyPanel").Visibility = Visibility.Visible;
        }

        private void StopCopy()
        {
            MediaCopy job = _copying;
            _copying = null;
            if (job != null) job.Cancel();
            Get<ProgressBar>("CopyBar").IsIndeterminate = false;
            Get<FrameworkElement>("CopyPanel").Visibility = Visibility.Collapsed;
        }

        /// <summary>Windows sometimes plays only the sound of a video it doesn't know. Then a copy is needed too.</summary>
        private void LookForPicture(string path)
        {
            Task.Factory.StartNew(() => new MediaCopy().HasPicture(path)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (t.Exception != null || !t.Result || _mediaPath != path || _playsCopy) return;
                CloseVideo();
                MakeCopy(path, false);
            })));
        }

        private void CloseVideo()
        {
            if (IsTalking) ShowVoice(false);
            Pause();
            _hasVideo = false;
            _videoLength = 0;
            CloseLink();
            _stuck.Stop();
            Media.Stop();
            // Without this, a song that is opened after a video is sometimes silent and closed for as long as it is.
            Media.Close();
            Media.Source = null;
            Media.IsMuted = false;
            NoVideo.Visibility = Visibility.Visible;
            FitStage();
        }

        private void FitStage()
        {
            double ratio = _hasVideo && Media.NaturalVideoWidth > 0 ? Media.NaturalVideoWidth / (double)Media.NaturalVideoHeight : 16.0 / 9;
            double w = VideoArea.ActualWidth, h = VideoArea.ActualHeight;
            if (w < 20 || h < 20) return;
            ShowLinkHint();
            if (_tubeFrame != null) { FitLink(w, h); return; }
            Stage.HorizontalAlignment = HorizontalAlignment.Center;
            Stage.VerticalAlignment = VerticalAlignment.Center;
            Stage.Margin = new Thickness(0);
            if (w / h > ratio) w = h * ratio; else h = w / ratio;
            Stage.Width = Math.Floor(w);
            Stage.Height = Math.Floor(h);
        }

        private void RunPreview()
        {
            if (_dragOrigin != null) return;
            if (_converting) { _convertAgain = true; return; }
            _converting = true;
            YouTubeConverter.Job job = YouTubeConverter.Prepare(_doc, _doc.Lines);
            Task.Factory.StartNew(() => YouTubeConverter.Preview(job)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                _converting = false;
                if (t.Exception != null) Status("The converter can't read a line: " + t.Exception.GetBaseException().Message);
                else if (_dragOrigin == null) Preview.SetLines(t.Result);
                if (_convertAgain) { _convertAgain = false; RunPreview(); }
            })));
        }

        /// <summary>Moves the playhead to a moment where the whole line can be seen, after its fade-in or halfway through its words.</summary>
        private void ShowLine(SubLine l)
        {
            RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            double d = l.Duration, into = r.FadeIn + 40;
            if (r.Chroma) into = Math.Max(into, 300);
            if (r.Karaoke != KaraokeMode.None) into = d / 2;
            Seek(l.Start + Math.Min(into, d / 2));
        }

        private double Now()
        {
            if (!_playing) return _pos;
            if (_tube != null) return _tube.Now;
            return _hasVideo ? Media.Position.TotalMilliseconds : _playFrom + _clock.Elapsed.TotalMilliseconds;
        }

        private void OnFrame(object sender, EventArgs e)
        {
            if (!_playing) return;
            double t = Now();
            if (_stopAt >= 0 && t >= _stopAt) { double end = _stopAt; bool recorded = _talk == Talk.Records; Pause(); if (!recorded) Seek(end - 1); return; }
            if (t >= Timeline.Length) { Pause(); return; }
            _pos = t;
            ShowTime(t);
            VoiceFrame(t);
            // A jump or the end of the recording can stop it.
            if (!_playing) return;
            _fancy.Play(t, Timeline.Sound);
        }

        private void ShowTime(double t)
        {
            Preview.Time = t;
            Timeline.SetPosition(t, _playing);
            _syncBar = true;
            SeekBar.Value = t;
            _syncBar = false;
            // Nobody can read the time 60 times a second.
            if (_playing && t > _timeShown && t < _timeShown + 45) return;
            _timeShown = t;
            TimeText.Text = Util.Time((long)t) + " / " + Util.Time((long)Timeline.Length);
        }

        private double _timeShown;

        public void Seek(double t)
        {
            if (_talk == Talk.Records && !_leading) StopTalking();
            _pos = Math.Max(0, Math.Min(Timeline.Length, t));
            _stopAt = -1;
            if (_hasVideo) Media.Position = TimeSpan.FromMilliseconds(_pos);
            if (_tube != null) _tube.Seek(_pos);
            _playFrom = _pos;
            if (_playing) _clock.Restart();
            ShowTime(_pos);
        }

        private void PlayPause()
        {
            if (_playing) { Pause(); return; }
            if (_pos >= Timeline.Length - 50) Seek(0);
            Play(-1);
        }

        private void PlayLine()
        {
            if (Current == null) return;
            Pause();
            Seek(Current.Start);
            Play(Current.End);
        }

        private void Play(double stopAt)
        {
            if (_talk == Talk.Counts && !_leading) StopTalking();
            Follow(stopAt);
            VoicePlays();
            if (_hasVideo) Media.Play();
            if (_tube != null) _tube.Play();
        }

        /// <summary>Follows a video that is playing with the time, the subtitles and the light.</summary>
        private void Follow(double stopAt)
        {
            // Following every frame keeps the whole window busy, so that only happens while something plays.
            CompositionTarget.Rendering -= OnFrame;
            CompositionTarget.Rendering += OnFrame;
            _playing = true;
            _stopAt = stopAt;
            _playFrom = _pos;
            _clock.Restart();
            PlayBtn.Content = "\uE769";
            if (_mini != null) _mini.Playing = true;
        }

        private void Pause()
        {
            if (_playing)
            {
                _pos = Math.Min(Now(), Timeline.Length);
                if (_hasVideo) Media.Pause();
                if (_tube != null) _tube.Pause();
            }
            CompositionTarget.Rendering -= OnFrame;
            _playing = false;
            if (_fancy != null) _fancy.Stop();
            _stopAt = -1;
            _clock.Reset();
            if (PlayBtn != null) PlayBtn.Content = "\uE768";
            if (_mini != null) _mini.Playing = false;
            if (_voice != null || _talk == Talk.Records) VoiceStops();
        }

        // ------------------------------------------------------------------ Dragging a subtitle on the video

        private bool StartDrag()
        {
            Pause();
            SubLine l = Current;
            Func<SubLine, bool> visible = x => x.Start <= _pos && _pos < x.End && !x.IsComment;
            if (l == null || !visible(l))
            {
                l = _doc.Lines.FirstOrDefault(visible);
                if (l == null) return false;
            }
            if (Current != l || Selected.Count != 1) Select(new[] { l });
            if (_rich.Advanced || _rich.HasMove) { Status("This line's position is set by its codes. Change it in the code box."); return false; }
            int a = _rich.Align ?? l.StyleObject.Alignment;
            double[] f = { 0.02, 0.5, 0.98 };
            _dragOrigin = new Point(_rich.PosX ?? _doc.ResX * f[(a - 1) % 3], _rich.PosY ?? _doc.ResY * f[2 - (a - 1) / 3]);
            return true;
        }

        private void DragTo(Vector move)
        {
            if (_dragOrigin == null || Current == null) return;
            double x = _dragOrigin.Value.X / _doc.ResX + move.X, y = _dragOrigin.Value.Y / _doc.ResY + move.Y;
            if (Math.Abs(x - 0.5) < 0.012) x = 0.5;
            if (Math.Abs(y - 0.5) < 0.012) y = 0.5;
            _rich.PosX = Math.Round(Math.Max(0, Math.Min(1, x)) * _doc.ResX, 1);
            _rich.PosY = Math.Round(Math.Max(0, Math.Min(1, y)) * _doc.ResY, 1);
            Current.Text = _rich.ToAss(Current.StyleObject, Current.Duration);
            Preview.SetLines(YouTubeConverter.Preview(YouTubeConverter.Prepare(_doc, new[] { Current })));
        }

        // ------------------------------------------------------------------ Keyboard

        private void OnKey(object sender, KeyEventArgs e)
        {
            // The tutorial has its own keys.
            if (_tour != null) return;
            ModifierKeys m = Keyboard.Modifiers;
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            bool typing = Keyboard.FocusedElement is TextBoxBase;
            Action act = null;
            if (m == ModifierKeys.Control && k == Key.V && !typing)
            {
                if (PasteLink()) e.Handled = true;
                return;
            }
            if (m == ModifierKeys.Control)
            {
                switch (k)
                {
                    case Key.N: act = NewFile; break;
                    case Key.O: act = OpenFile; break;
                    case Key.F: act = () => ShowFind(true, false); break;
                    case Key.H: act = () => ShowFind(true, true); break;
                    case Key.S: act = Save; break;
                    case Key.E: act = ExportYouTube; break;
                    case Key.Z: act = Undo; break;
                    case Key.Y: act = Redo; break;
                    case Key.D: act = Duplicate; break;
                    case Key.OemPlus: case Key.Add: act = () => Timeline.Zoom(1.6); break;
                    case Key.OemMinus: case Key.Subtract: act = () => Timeline.Zoom(1 / 1.6); break;
                    case Key.D0: case Key.NumPad0: act = () => Timeline.ShowAll(); break;
                    case Key.L: act = PlayLine; break;
                    case Key.T: act = SpeechToText; break;
                    case Key.OemComma: act = OpenSettings; break;
                    case Key.Space: act = PlayPause; break;
                    case Key.Enter: act = () => AddLine(_pos); break;
                    case Key.B: act = () => Toggle('b'); break;
                    case Key.I: act = () => Toggle('i'); break;
                    case Key.U: act = () => Toggle('u'); break;
                }
                int person = k >= Key.D1 && k <= Key.D9 ? k - Key.D1 : k >= Key.NumPad1 && k <= Key.NumPad9 ? k - Key.NumPad1 : -1;
                if (person >= 0 && person < CrewPreset.People.Length) act = () => ApplyCrew(CrewPreset.People[person]);
            }
            else if (m == (ModifierKeys.Control | ModifierKeys.Shift) && k == Key.Z) act = Redo;
            else if (m == (ModifierKeys.Control | ModifierKeys.Shift) && k == Key.E) act = ExportSrt;
            else if (m == (ModifierKeys.Control | ModifierKeys.Shift) && k == Key.U) act = ToggleCaps;
            else if (m == ModifierKeys.Shift && k == Key.F3) act = () => FindNext(-1);
            else if (m == ModifierKeys.Alt && k == Key.Left) act = () => Seek(_pos - 1000);
            else if (m == ModifierKeys.Alt && k == Key.Right) act = () => Seek(_pos + 1000);
            else if (m == ModifierKeys.None)
            {
                if (k == Key.F11) act = () => FullScreen(!_full);
                else if (k == Key.F1) act = StartTour;
                else if (k == Key.Escape && IsFollowing) act = StopFollow;
                else if (k == Key.Escape && _full) act = () => FullScreen(false);
                else if (k == Key.R && IsTalking && !typing) act = () => { if (_talk == Talk.No) StartTalking(); else StopTalking(); };
                else if (k == Key.Escape && IsTalking) act = () => { if (_talk != Talk.No) StopTalking(); else ShowVoice(false); };
                else if (k == Key.F3) act = () => FindNext(1);
                else if (k == Key.F7) act = SetStartHere;
                else if (k == Key.F8) act = SetEndHere;
                else if (k == Key.Delete && List.IsKeyboardFocusWithin) act = DeleteLines;
                else if (k == Key.Space && !typing && (List.IsKeyboardFocusWithin || Keyboard.FocusedElement == this || Keyboard.FocusedElement == null)) act = PlayPause;
            }
            if (act == null) return;
            e.Handled = true;
            act();
        }
    }
}
