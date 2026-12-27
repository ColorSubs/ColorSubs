using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

namespace YTColorSubtitles
{
    /// <summary>What the big button does with everything that was heard.</summary>
    public class MagicOptions
    {
        public bool People = true, Songs = true, Shouts = true, Whispers = true, Long = true, Sounds = true, Tidy = true;
        public KaraokeMode SongEffect = KaraokeMode.CurrentWord;
    }

    /// <summary>Makes finished subtitles out of what was heard in a video.</summary>
    public static class Maker
    {
        /// <summary>From here on a piece counts as shouted. Measured on a cartoon: the ones above were all shouts.</summary>
        public const double Loud = 0.38;

        private const double WhisperSize = 0.75, WhisperInk = 0.72;

        /// <summary>The look of a whisper: small, slanted and a bit see-through.</summary>
        public static bool Soften(SubLine l)
        {
            RichLine t = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            if (t.Advanced) return false;
            foreach (RunFmt run in t.Runs)
            {
                Color c = run.Text ?? l.StyleObject.Primary;
                run.Size = Math.Round((run.Size ?? l.StyleObject.Size) * WhisperSize, 2);
                run.Text = Color.FromArgb((byte)(c.A * WhisperInk), c.R, c.G, c.B);
                run.I = true;
            }
            l.Text = t.ToAss(l.StyleObject, l.Duration);
            return true;
        }

        public static bool IsSoft(SubLine l)
        {
            if (l.Text.IndexOf("\\1a", StringComparison.Ordinal) < 0) return false;
            RichLine t = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            return !t.Advanced && t.Runs.Any() && t.Runs.All(r => r.I == true && r.Text != null && r.Text.Value.A < 255 && r.Size != null && r.Size < l.StyleObject.Size);
        }

        /// <summary>Fills a file that has no lines. Returns a sentence about what is in it.</summary>
        public static string Build(SubDoc d, SpeechResult r, MagicOptions o)
        {
            List<SpokenSegment> sung = o.Songs ? r.Segments.Where(s => s.Sung).ToList() : new List<SpokenSegment>(), said = r.Segments.Except(sung).ToList();
            int longer = o.Long ? said.Sum(s => s.Words.Count(w => w.Held > 0 && LongWords.Make(w.Text, w.Held, r.Language) != w.Text)) : 0;
            if (longer > 0) said = LongWords.In(said, r.Language);
            bool people = o.People && r.People > 0;
            // People who talk at the same time each have a row. A song has one line at a time.
            List<SpokenLine> lines = SpeechJob.MakeLines(said, 42, people ? CrewPreset.StayMs : 600, people);
            // "Wait. I'm a monster." is one subtitle, but a scream keeps its own.
            lines = lines.GroupBy(l => l.Who).SelectMany(g => SpeechJob.JoinShort(g.ToList(), 42, (a, b) => a.From.Shout >= Loud == b.From.Shout >= Loud && a.From.Whisper == b.From.Whisper)).ToList();
            HashSet<SpokenLine> songs = new HashSet<SpokenLine>(SpeechJob.JoinShort(SpeechJob.MakeLines(sung, 38, 600, false), 44));
            lines = lines.Concat(songs).OrderBy(l => l.Start).ToList();
            List<SubLine> made = new List<SubLine>();
            SubStyle st = d.BaseStyle;
            foreach (SpokenLine s in lines)
            {
                RichLine t = new RichLine { Words = s.Words };
                t.Runs.Add(new RunFmt { T = Util.SafeText(s.Text) });
                t.TidyWords();
                if (songs.Contains(s)) MainWindow.SetEffect(t, st, o.SongEffect);
                SubLine l = d.Add(s.Start, s.End, st.Name, t.ToAss(st, s.End - s.Start));
                l.Unsure = s.Marks;
                made.Add(l);
            }
            d.Language = r.Language;
            Dictionary<int, string> names = new Dictionary<int, string>();
            List<int> who = lines.Select(l => l.Who).ToList();
            if (people)
            {
                MainWindow.PaintPeople(d, made, who, KaraokeMode.None, r.Persons);
                for (int i = 0; i < made.Count; i++) if (who[i] >= 0) names[who[i]] = made[i].Actor;
            }
            HashSet<SpokenSegment> loud = new HashSet<SpokenSegment>(), quiet = new HashSet<SpokenSegment>();
            for (int i = 0; i < lines.Count; i++)
            {
                SubLine l = made[i];
                if (songs.Contains(lines[i]))
                {
                    RichLine t = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                    if (t.Advanced) continue;
                    MainWindow.SetNotes(t, 0, t.Plain.Length, MainWindow.MusicNotes[0], l.Duration);
                    l.Text = t.ToAss(l.StyleObject, l.Duration);
                }
                else if (o.Shouts && lines[i].From != null && lines[i].From.Shout >= Loud)
                {
                    RichLine t = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                    if (t.Advanced) continue;
                    t.Shake = 5;
                    l.Text = t.ToAss(l.StyleObject, l.Duration);
                    Caps.Change(l, true, 0, -1, d.Language);
                    loud.Add(lines[i].From);
                }
                else if (o.Whispers && lines[i].From != null && lines[i].From.Whisper)
                {
                    if (Soften(l)) quiet.Add(lines[i].From);
                }
            }
            int sounds = 0;
            if (o.Sounds)
                // Instruments sound like all kinds of animals.
                sounds = SoundWords.AddAll(d, r.Sounds.Where(h => h.Score >= 0.5 && !r.Segments.Any(s => s.Sung && s.Start - 2000 < h.End && s.End + 2000 > h.Start)), true).Count;
            d.Sort();
            if (o.Tidy) MainWindow.Repair(d, new FixPlan(d, null, 0, null) { Words = false, Fast = false });
            d.Sort();
            d.DropUnusedVariants();
            return Tell(made.Count(d.Lines.Contains), names, who, Songs(lines, songs), loud.Count, quiet.Count, longer, sounds);
        }

        /// <summary>How many songs there are. Lines that are far apart belong to different ones.</summary>
        private static int Songs(List<SpokenLine> lines, HashSet<SpokenLine> songs)
        {
            int n = 0;
            long last = long.MinValue;
            foreach (SpokenLine l in lines.Where(songs.Contains)) { if (last == long.MinValue || l.Start - last > 45000) n++; last = l.End; }
            return n;
        }

        private static string Tell(int lines, Dictionary<int, string> names, List<int> who, int songs, int shouted, int whispered, int longer, int sounds)
        {
            List<string> has = new List<string>();
            if (names.Count > 1) has.Add(names.Count + " people");
            if (songs > 0) has.Add(songs == 1 ? "a song" : songs + " songs");
            if (shouted > 0) has.Add(shouted == 1 ? "1 scream" : shouted + " screams");
            if (whispered > 0) has.Add(whispered == 1 ? "1 whisper" : whispered + " whispers");
            if (longer > 0) has.Add(longer == 1 ? "1 looong word" : longer + " looong words");
            if (sounds > 0) has.Add(sounds == 1 ? "1 sound" : sounds + " sounds");
            return lines + (lines == 1 ? " subtitle" : " subtitles") + (has.Count == 0 ? "" : " with " + (has.Count == 1 ? has[0] : string.Join(", ", has.Take(has.Count - 1)) + " and " + has.Last())) + ".";
        }

        /// <summary>The choices for the program that listens.</summary>
        public static SpeechOptions Hearing(MagicOptions o, string media, string language, bool team = false)
        {
            int model = Array.FindLastIndex(SpeechTools.AllModels, m => m.IsHere);
            return new SpeechOptions
            {
                Media = media, Engine = SpeechEngine.Both, Model = SpeechTools.AllModels[model < 0 ? 1 : model], Language = language, Clean = true, Twice = true, Team = team, Scene = o.Songs || o.Shouts || o.Whispers || o.Long || o.Sounds, Colors = o.People,
                Hints = MainWindow.Hints(), Replace = true
            };
        }
    }

    /// <summary>The last things that were heard, one under the other, while it works.</summary>
    public class LiveText : Border
    {
        private readonly StackPanel _rows = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        private const int Show = 4;

        public LiveText()
        {
            Height = 92;
            Margin = new Thickness(0, 4, 0, 6);
            Padding = new Thickness(12, 6, 12, 8);
            ClipToBounds = true;
            Visibility = Visibility.Collapsed;
            SetResourceReference(BackgroundProperty, "Field");
            SetResourceReference(CornerRadiusProperty, "RoundField");
            Child = _rows;
        }

        public int Count { get; private set; }

        public void Add(string text)
        {
            Count++;
            Visibility = Visibility.Visible;
            TextBlock t = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 19 };
            _rows.Children.Add(t);
            while (_rows.Children.Count > Show) _rows.Children.RemoveAt(0);
            // The newest one is bright, and the others fade away upwards.
            for (int i = 0; i < _rows.Children.Count; i++) _rows.Children[i].Opacity = 1 - 0.24 * (_rows.Children.Count - 1 - i);
        }

        public void Clear() { _rows.Children.Clear(); Count = 0; Visibility = Visibility.Collapsed; }
    }

    /// <summary>One button for everything: the words, the people, the songs, the screaming and the sounds. For one video or for many.</summary>
    public class MagicWindow : WorkWindow<SpeechResult>
    {
        private readonly List<string> _files = new List<string>();
        private readonly TextBlock _list = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19, MaxHeight = 80, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly ComboBox _language = new ComboBox { Width = 230 };
        private readonly Dictionary<string, CheckBox> _ticks = new Dictionary<string, CheckBox>();
        private readonly CheckBox _team = new CheckBox { Content = "Two more whispers check the words, so you can pick the right one", Margin = new Thickness(0, 6, 0, 2), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "They find more mistakes. It takes about as long as the video itself, on top of the rest." };
        private readonly CheckBox _youtube = new CheckBox { Content = "Also make the files for YouTube (.ytt)", IsChecked = true, Margin = new Thickness(0, 6, 0, 2) };

        public MagicOptions Magic { get; private set; }
        public string Media { get { return _files.Count == 1 ? _files[0] : null; } }
        /// <summary>The subtitle files that were made, when there were many videos.</summary>
        public readonly List<string> Made = new List<string>();
        /// <summary>The videos that didn't work, and why.</summary>
        public readonly List<string> Bad = new List<string>();
        public bool HadMany { get; private set; }

        public MagicWindow(IEnumerable<string> files, bool hasLines) : base("Make my subtitles", 520)
        {
            TextBlock what = new TextBlock { Text = "The app writes finished subtitles for the whole video. Get yourself a snack, and come back when it's done.", TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 0, 0, 12) };
            Form.Children.Add(what);
            DockPanel row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            StackPanel pick = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            Button file = new Button { Content = "Choose videos" }, folder = new Button { Content = "Whole folder", Margin = new Thickness(6, 0, 0, 0) };
            pick.Children.Add(file);
            pick.Children.Add(folder);
            DockPanel.SetDock(pick, Dock.Right);
            row.Children.Add(pick);
            _list.Margin = new Thickness(0, 4, 10, 0);
            row.Children.Add(_list);
            Form.Children.Add(row);

            string off = AppSettings.Get("magicoff", "");
            foreach (string[] t in new[]
            {
                new[] { "people", "A color for each person, and their names when I know the voice" }, new[] { "songs", "Songs with \u266A and words that light up" }, new[] { "shouts", "Screaming in ALL CAPS, and it shakes" },
                new[] { "whispers", "Whispering in small, soft letters" }, new[] { "long", "Looong words, like NOOOOO" },
                new[] { "sounds", "Sounds like [door slams]" }, new[] { "tidy", "Clean up at the end, like the Fix button" }
            })
            {
                CheckBox c = new CheckBox { Content = t[1], IsChecked = !off.Split('|').Contains(t[0]), Margin = new Thickness(0, 6, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
                c.Click += delegate { Refresh(); };
                _ticks[t[0]] = c;
                Form.Children.Add(c);
            }
            _team.IsChecked = AppSettings.Get("team", "") == "1";
            _team.Click += delegate { Refresh(); };
            Form.Children.Add(_team);
            Form.Children.Add(_youtube);
            _language.Items.Add(new ComboBoxItem { Content = "Find out by itself", Tag = "" });
            foreach (string l in SpeechTools.Languages) _language.Items.Add(new ComboBoxItem { Content = l.Substring(3) + (l[2] == '*' ? "" : " (no exact word times)"), Tag = l.Substring(0, 2) });
            _language.SelectedIndex = 0;
            DockPanel language = Row("Language", _language);
            language.Margin = new Thickness(0, 10, 0, 0);
            Form.Children.Add(language);
            _language.SelectionChanged += delegate { Refresh(); };
            _hasLines = hasLines;
            file.Click += delegate
            {
                OpenFileDialog f = new OpenFileDialog { Title = Lang.T("Choose one video or many"), Filter = MainWindow.MediaFilter, Multiselect = true };
                if (f.ShowDialog(this) == true) Use(f.FileNames);
            };
            folder.Click += delegate
            {
                string f = FolderPicker.Show(this, Lang.T("Choose the folder with your videos"), _files.Count > 0 ? Path.GetDirectoryName(_files[0]) : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
                if (f == null) return;
                string[] all = VideosIn(f);
                if (all.Length == 0) State.Text = "There are no videos in this folder."; else Use(all);
            };
            Use(files);
        }

        private readonly bool _hasLines;

        /// <summary>The videos in a folder, in the order in which people count: 2 before 10.</summary>
        public static string[] VideosIn(string folder)
        {
            try
            {
                return Directory.GetFiles(folder).Where(f => MediaFiles.IsMedia(Path.GetExtension(f).ToLowerInvariant()))
                    .OrderBy(f => System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(f), @"\d+", m => m.Value.PadLeft(10, '0')), StringComparer.CurrentCultureIgnoreCase).ToArray();
            }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        public void Use(IEnumerable<string> files)
        {
            List<string> now = files.Where(f => f != null).ToList();
            if (now.Count != 1 || _files.Count != 1 || now[0] != _files[0]) Length = _files.Count == 0 && now.Count == 1 ? Length : 0;
            _files.Clear();
            _files.AddRange(now);
            State.Text = "";
            Refresh();
        }

        private bool On(string key) { return _ticks[key].IsChecked == true; }

        private MagicOptions Read() { return new MagicOptions { People = On("people"), Songs = On("songs"), Shouts = On("shouts"), Whispers = On("whispers"), Long = On("long"), Sounds = On("sounds"), Tidy = On("tidy") }; }
        private string Language3 { get { return (string)((ComboBoxItem)_language.SelectedItem).Tag; } }

        private void Refresh()
        {
            bool many = _files.Count > 1;
            _list.Text = _files.Count == 0 ? "Choose a video first" : many ? _files.Count + " videos: " + string.Join(", ", _files.Take(4).Select(Path.GetFileNameWithoutExtension)) + (_files.Count > 4 ? " and more" : "") : Path.GetFileName(_files[0]);
            _list.ToolTip = string.Join("\n", _files.Take(30));
            _youtube.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
            SpeechOptions o = Maker.Hearing(Read(), _files.FirstOrDefault(), Language3, _team.IsChecked == true);
            List<string> missing = SpeechTools.Missing(o);
            if (o.Scene) missing.AddRange(SpeechJob.MissingForSounds().Where(m => !missing.Contains(m)));
            Note.Text = (many ? "Every video gets its own subtitle file in \"" + Path.GetFileName(AppSettings.SubtitleFolder.TrimEnd('\\')) + "\". You can stop at any time, and the finished ones stay." : _hasLines ? "The subtitles you have now are replaced, and Ctrl+Z brings them back." : "It works on your own PC, and nothing is sent anywhere.") + (_team.IsChecked == true ? " With the two extra whispers it takes a lot longer." : "")
                + (missing.Count > 0 ? " The first start downloads " + string.Join(" and ", missing) + "." : "");
            StartButton.Content = missing.Count > 0 ? "Download and start" : many ? "Make all " + _files.Count : "Make my subtitles";
            StartButton.IsEnabled = _files.Count > 0;
        }

        /// <summary>A name for a new file that doesn't take the place of another one.</summary>
        private static string FreeName(string folder, string name, string ext)
        {
            string p = Path.Combine(folder, name + ext);
            for (int i = 2; File.Exists(p); i++) p = Path.Combine(folder, name + " (" + i + ")" + ext);
            return p;
        }

        protected override Func<SpeechJob, SpeechResult> Prepare()
        {
            MagicOptions magic = Magic = Read();
            bool team = _team.IsChecked == true;
            AppSettings.Set("team", team ? "1" : "");
            string language = Language3, folder = AppSettings.SubtitleFolder;
            List<string> files = _files.ToList();
            AppSettings.Set("magicoff", string.Join("|", _ticks.Where(t => t.Value.IsChecked != true).Select(t => t.Key)));
            Kind = "magic" + (magic.People ? "p" : "") + (magic.Songs || magic.Shouts || magic.Whispers || magic.Long || magic.Sounds ? "s" : "") + (team ? "t" : "");
            HadMany = files.Count > 1;
            if (!HadMany)
            {
                SpeechOptions one = Maker.Hearing(magic, files[0], language, team);
                return job => job.Run(one);
            }
            bool youtube = _youtube.IsChecked == true;
            Length = 0;
            return job =>
            {
                Directory.CreateDirectory(folder);
                for (int i = 0; i < files.Count; i++)
                {
                    string file = files[i];
                    job.PartOf(i, files.Count, "Video " + (i + 1) + " of " + files.Count + ". ");
                    try
                    {
                        SpeechResult r = job.Run(Maker.Hearing(magic, file, language, team));
                        if (r.Segments.Count == 0) { Bad.Add(Path.GetFileName(file) + ": no words were found"); continue; }
                        SubDoc d = SubDoc.CreateNew();
                        d.Lines.Clear();
                        Maker.Build(d, r, magic);
                        string p = FreeName(folder, ManyLanguages.SafeName(Path.GetFileNameWithoutExtension(file)), ".ass");
                        File.WriteAllText(p, d.ToAss(), new UTF8Encoding(true));
                        VideoMemory.Set(p, file, 0);
                        if (youtube) YouTubeConverter.Export(YouTubeConverter.Prepare(d, d.Lines), Path.ChangeExtension(p, ".ytt"));
                        lock (Made) Made.Add(p);
                    }
                    // One broken video must not stop a whole night of work.
                    catch (SpeechException ex) { Bad.Add(Path.GetFileName(file) + ": " + ex.Message); Log.Write("Make my subtitles, " + Path.GetExtension(file), ex); }
                    catch (IOException ex) { Bad.Add(Path.GetFileName(file) + ": " + ex.Message); Log.Write("Make my subtitles, " + Path.GetExtension(file), ex); }
                }
                return new SpeechResult();
            };
        }

        protected override string Problem(SpeechResult result) { return !HadMany && result.Segments.Count == 0 ? "No words were found in this video." : null; }
    }

    /// <summary>Listens again to a part that came out wrong.</summary>
    public class AgainWindow : WorkWindow<SpeechResult>
    {
        private readonly SpeechOptions _o;

        public AgainWindow(SpeechOptions o, double from, double to) : base("Listen again", 420)
        {
            _o = o;
            Kind = "again";
            Form.Children.Add(new TextBlock { Text = "It listens to " + WorkClock.Clock(from / 1000) + " to " + WorkClock.Clock(to / 1000 + 0.99) + " again, in another way than before.", TextWrapping = TextWrapping.Wrap, LineHeight = 20 });
            Note.Visibility = Visibility.Collapsed;
            StartButton.Content = "Again";
            Loaded += delegate { Go(); };
        }

        protected override Func<SpeechJob, SpeechResult> Prepare() { return job => job.Run(_o); }
        protected override string Problem(SpeechResult result) { return result.Segments.Count == 0 ? "It didn't hear any words there this time." : null; }
    }

    public partial class MainWindow
    {
        private void WireMagic()
        {
            Get<Button>("MagicBtn").Click += delegate { MakeAll(_mediaPath == null ? new string[0] : new[] { _mediaPath }); };
            Get<Button>("MagicBtn2").Click += delegate { MakeAll(_mediaPath == null ? new string[0] : new[] { _mediaPath }); };
            Get<Button>("CheckAgainBtn").Click += delegate { ListenToPart(); };
            ContextMenu menu = new ContextMenu();
            List.ContextMenu = menu;
            List.ContextMenuOpening += (o, e) =>
            {
                menu.Items.Clear();
                int n = Selected.Count;
                if (n == 0) { e.Handled = true; return; }
                Action<string, bool, Action> add = (text, on, act) => { MenuItem i = new MenuItem { Header = text, IsEnabled = on }; i.Click += delegate { act(); }; menu.Items.Add(i); };
                add("Play", true, PlayLine);
                add(n == 1 ? "Listen again and write it new" : "Listen again and write these " + n + " new", _mediaPath != null, ListenToPart);
                menu.Items.Add(new Separator());
                add("ALL CAPS on or off", true, ToggleCaps);
                add("Put \u266A around " + (n == 1 ? "it" : "them"), true, () => NotesOnLines(MusicNotes[0]));
                add("Duplicate", true, Duplicate);
                add("Delete", true, DeleteLines);
            };
        }

        /// <summary>The big button.</summary>
        private void MakeAll(IEnumerable<string> files)
        {
            Pause();
            MagicWindow w = new MagicWindow(files, !OnlySampleLine) { Owner = this, Length = _videoLength / 1000 };
            bool done = w.ShowDialog() == true;
            if (w.HadMany) { TellMany(w, done); return; }
            if (!done) return;
            if (!string.Equals(_mediaPath, w.Media, StringComparison.OrdinalIgnoreCase)) LoadVideo(w.Media);
            string text = ApplyMagic(w.Result, w.Magic);
            Status("Done! " + text + " It took " + WorkClock.Clock(w.Took) + "." + (w.Result.Note.Length > 0 ? " " + w.Result.Note : ""));
        }

        /// <summary>Puts finished subtitles into the open file, as one undo step.</summary>
        public string ApplyMagic(SpeechResult r, MagicOptions o)
        {
            _restoring = true;
            _doc.Lines.Clear();
            string text = Maker.Build(_doc, r, o);
            _restoring = false;
            Select(_doc.Lines.Take(1));
            Commit(null);
            if (Current != null) ShowLine(Current);
            CountMagic(r, o);
            if (_doc.People.Keys.Any(IsUnknown)) text += " Press Names to say who is who.";
            return text;
        }

        private void TellMany(MagicWindow w, bool done)
        {
            if (w.Made.Count + w.Bad.Count == 0) return;
            string folder = w.Made.Count > 0 ? Path.GetDirectoryName(w.Made[0]) : AppSettings.SubtitleFolder;
            if (w.Made.Count > 0)
            {
                Badges.Saved(w.Made.Select(f => new KeyValuePair<string, int>(f, Badges.LinesIn(f))));
                Badges.Best("folder", w.Made.Count);
            }
            Status(w.Made.Count + (w.Made.Count == 1 ? " video is" : " videos are") + " done. The subtitles are in " + folder);
            string bad = w.Bad.Count == 0 ? "" : "\n\nThese didn't work:\n" + string.Join("\n", w.Bad.Take(6)) + (w.Bad.Count > 6 ? "\nand " + (w.Bad.Count - 6) + " more" : "");
            int r = Dialog.Show(this, w.Made.Count == 1 ? "1 video is done" : w.Made.Count + " videos are done", (w.Made.Count == 0 ? "" : "Their subtitles are in \"" + folder + "\". Open them one after the other, and the video comes with them. Look at the marked words first.") + (done ? "" : "\n\nThe others weren't finished.") + bad,
                w.Made.Count == 0 ? new[] { "OK" } : new[] { "Open the first", "Open folder", "Done" });
            if (w.Made.Count == 0) return;
            if (r == 0) OpenAny(w.Made[0]);
            if (r == 1) Process.Start("explorer.exe", "\"" + folder + "\"");
        }

        // ---------------------------------------------------------------- Listening again to a part

        private int _again;
        private string _againAt;

        /// <summary>Listens again to where the selected subtitles are, and writes them new.</summary>
        private void ListenToPart()
        {
            List<SubLine> old = Selected.Where(l => !l.IsComment && l.End > l.Start).OrderBy(l => l.Start).ToList();
            // A door that slams in between keeps its subtitle.
            if (old.Any(l => !Util.StripTags(l.Text).StartsWith("["))) old = old.Where(l => !Util.StripTags(l.Text).StartsWith("[")).ToList();
            if (old.Count == 0) return;
            if (_mediaPath == null) { Dialog.Show(this, "No video yet", "Load the video file first, and then the app can listen to it.", "OK"); return; }
            Pause();
            double from = Math.Max(0, old.First().Start - 500), to = old.Max(l => l.End) + 500;
            // Not the words of the neighbours, who keep their subtitles.
            SubLine next = _doc.Lines.Where(l => !l.IsComment && !old.Contains(l) && l.Start > old.Last().Start && !Util.StripTags(l.Text).StartsWith("[")).OrderBy(l => l.Start).FirstOrDefault(), prior = _doc.Lines.Where(l => !l.IsComment && !old.Contains(l) && l.Start < old.First().Start && !Util.StripTags(l.Text).StartsWith("[")).OrderBy(l => l.End).LastOrDefault();
            // The own last word has to fit in, with a moment to breathe.
            if (next != null) to = Math.Max(old.Max(l => l.End) + 200, Math.Min(to, next.Start + 60));
            if (prior != null) from = Math.Min(old.First().Start, Math.Max(from, prior.End - 250));
            if (to - from > 120000) { Dialog.Show(this, "That's a lot", "Select less than two minutes for this. For more, use Speech to text.", "OK"); return; }
            // Every time in another way, because the same way would give the same words.
            string at = old.First().Start + "-" + old.Last().End;
            _again = at == _againAt ? _again + 1 : 0;
            _againAt = at;
            SpeechOptions o = Maker.Hearing(new MagicOptions(), _mediaPath, _doc.Language ?? "");
            o.Scene = o.Twice = o.Colors = false;
            o.From = from;
            o.To = to;
            o.Attempt = _again % 3;
            AgainWindow w = new AgainWindow(o, from, to) { Owner = this, Length = (to - from) / 1000 };
            if (w.ShowDialog() == true) ApplyPart(w.Result, old);
        }

        /// <summary>Puts new words in the place of some lines. Every new line looks like the old one that was there at that time.</summary>
        public void ApplyPart(SpeechResult r, List<SubLine> old)
        {
            int longest = Math.Max(30, Math.Min(84, old.Max(l => RichLine.Parse(l.Text, l.StyleObject, l.Duration).Plain.Length) + 4));
            List<SpokenLine> spoken = SpeechJob.MakeLines(r.Segments, longest, 400, false);
            if (spoken.Count == 0) return;
            string before = string.Join(" ", old.Select(l => Util.StripTags(l.Text).Replace("\n", " ").Trim())), after = string.Join(" ", spoken.Select(s => s.Text));
            List<SubLine> added = new List<SubLine>();
            _restoring = true;
            foreach (SpokenLine s in spoken)
            {
                SubLine like = old.OrderByDescending(l => Math.Min(l.End, s.End) - Math.Max(l.Start, s.Start)).First();
                RichLine t = RichLine.Parse(like.Text, like.StyleObject, like.Duration);
                if (t.Advanced) t = new RichLine();
                bool notes = HasNotes(t.Plain, MusicNotes[0]), dash = RichLine.HasDash(t.Plain), caps = Caps.IsOn(t.Plain);
                RunFmt look = t.Runs.FirstOrDefault(x => x.T.Trim().Length > 0) ?? new RunFmt();
                t.Runs = new List<RunFmt> { look.With(Util.SafeText(s.Text)) };
                t.Words = s.Words;
                t.TidyWords();
                long length = s.End - s.Start;
                if (dash && like == old.First() && added.Count == 0) t.SetDash(true, length);
                if (notes) SetNotes(t, 0, t.Plain.Length, MusicNotes[0], length);
                SubLine n = _doc.Add(s.Start, s.End, like.Style, t.ToAss(like.StyleObject, length));
                n.Actor = like.Actor;
                if (caps) Caps.Change(n, true, 0, -1, _doc.Language);
                added.Add(n);
            }
            foreach (SubLine l in old) _doc.Lines.Remove(l);
            // The neighbours keep their places.
            SubLine prior = _doc.Lines.Where(l => !added.Contains(l) && l.Start < added[0].Start && l.End > added[0].Start && l.Style == added[0].Style).OrderBy(l => l.Start).LastOrDefault();
            if (prior != null && added[0].End - prior.End > 300) added[0].Start = prior.End;
            _restoring = false;
            SortLines();
            _doc.Renumber();
            Select(added);
            Commit(null);
            ShowLine(added[0]);
            Status(string.Equals(before.Trim(), after.Trim(), StringComparison.CurrentCultureIgnoreCase) ? "It heard the same words again, so they are probably right." : "Written new. Is it still wrong? Do it again, and it listens in another way. Ctrl+Z brings the old words back.");
        }
    }
}
