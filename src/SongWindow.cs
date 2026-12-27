using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace YTColorSubtitles
{
    /// <summary>Everything a music video needs in one go: the words, their times, a look and the notes.</summary>
    public class SongWindow : WorkWindow<SpeechResult>
    {
        /// <summary>A line of a song with its two notes still fits in one row.</summary>
        private const int LineLength = 38;
        private readonly List<SpokenSegment> _own;
        private readonly TextBlock _file = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly ComboBox _words = new ComboBox { Width = 270 }, _language = new ComboBox { Width = 270 }, _look = new ComboBox { Width = 270, MaxDropDownHeight = 420 }, _effect = new ComboBox { Width = 270 };
        private readonly CheckBox _notes = new CheckBox { Content = "\u266A around every line \u266A", Margin = new Thickness(0, 8, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly CheckBox _clean = new CheckBox { Content = "Turn the music down first, to hear the singer better", Margin = new Thickness(0, 6, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly CheckBox _caps = new CheckBox { Content = "ALL CAPS", Margin = new Thickness(0, 6, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
        private string _media;

        public SpeechOptions Options { get; private set; }

        /// <param name="own">The subtitles that are there already, which can be used as the words of the song.</param>
        public SongWindow(string media, List<SpokenSegment> own) : base("Song", 500)
        {
            _media = media;
            _own = own;
            Kind = "song";
            Button pick = new Button { Content = "Choose file" };
            DockPanel file = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(pick, Dock.Right);
            file.Children.Add(pick);
            file.Children.Add(_file);
            Form.Children.Add(file);

            _words.Items.Add("Listen and write them for me");
            _words.Items.Add("Use the subtitles I have now");
            _words.SelectedIndex = own.Count > 0 ? 1 : 0;
            DockPanel words = Row("The words", _words);
            words.Visibility = own.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Form.Children.Add(words);

            _language.Items.Add(new ComboBoxItem { Content = "Find out by itself", Tag = "" });
            foreach (string l in SpeechTools.Languages) _language.Items.Add(new ComboBoxItem { Content = l.Substring(3) + (l[2] == '*' ? "" : " (no exact word times)"), Tag = l.Substring(0, 2) });
            _language.SelectedIndex = 0;
            Form.Children.Add(Row("Language of the song", _language));

            string look = CrewPreset.NewName(AppSettings.Get("songlook", ""));
            _look.Items.Add(new ComboBoxItem { Content = "The look I use now", Tag = "" });
            foreach (string l in Names.Looks) _look.Items.Add(new ComboBoxItem { Content = NamesWindow.Sample(l), Tag = l });
            _look.SelectedItem = _look.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == look) ?? _look.Items[0];
            Form.Children.Add(Row("Look", _look));

            // The first effect is "No karaoke", and then this button would have little to do.
            foreach (string s in Ui.WordEffects.Skip(1)) _effect.Items.Add(s);
            _effect.SelectedIndex = Math.Max(0, Math.Min(_effect.Items.Count - 1, Util.ParseInt(AppSettings.Get("songeffect", ((int)KaraokeMode.CurrentWord).ToString(Util.Inv)), 1) - 1));
            Form.Children.Add(Row("When a word is sung", _effect));

            _notes.IsChecked = AppSettings.Get("songnotes", "1") == "1";
            _caps.IsChecked = AppSettings.Get("songcaps", "0") == "1";
            _clean.IsChecked = AppSettings.Get("songclean", "1") == "1";
            Form.Children.Add(_notes);
            Form.Children.Add(_caps);
            Form.Children.Add(_clean);
            _clean.Click += delegate { Refresh(); };

            pick.Click += delegate
            {
                OpenFileDialog f = new OpenFileDialog { Title = Lang.T("Choose the music video or song"), Filter = MainWindow.MediaFilter };
                if (f.ShowDialog(this) == true) { if (f.FileName != _media) Length = 0; _media = f.FileName; Refresh(); }
            };
            foreach (ComboBox c in new[] { _words, _language }) c.SelectionChanged += delegate { Refresh(); };
            Refresh();
        }

        private SpeechOptions Read()
        {
            // The best model that is here already, so nothing big is downloaded without a reason.
            int model = Array.FindLastIndex(SpeechTools.AllModels, m => m.IsHere);
            return new SpeechOptions
            {
                Media = _media, Engine = SpeechEngine.Both, Model = SpeechTools.AllModels[model < 0 ? 1 : model], Language = (string)((ComboBoxItem)_language.SelectedItem).Tag,
                Match = _words.SelectedIndex == 1 ? _own : null, MaxChars = LineLength, Effect = (KaraokeMode)(_effect.SelectedIndex + 1), Replace = true,
                Clean = _clean.IsChecked == true, Twice = _clean.IsChecked == true && _words.SelectedIndex == 0, Hints = MainWindow.Hints(), Song = true, Look = (string)((ComboBoxItem)_look.SelectedItem).Tag, Notes = _notes.IsChecked == true, Caps = _caps.IsChecked == true
            };
        }

        private void Refresh()
        {
            _file.Text = _media == null ? "Choose your music video first" : Path.GetFileName(_media);
            _file.ToolTip = _media;
            SpeechOptions o = Read();
            List<string> missing = SpeechTools.Missing(o);
            Note.Text = (o.Match != null ? "Your words and their places stay. The app listens when each word is sung." : "The app writes the words of the song and listens when each one is sung. It can hear some words wrong, so read them once.")
                + (o.Match == null && _own.Count > 0 ? " The subtitles you have now are replaced, and Ctrl+Z brings them back." : "")
                + (missing.Count > 0 ? " The first start downloads " + string.Join(" and ", missing) + "." : "")
                // The language decides the size of this download, so say it before a big one starts by itself.
                + (o.Language.Length == 0 && !SpeechTools.HasTiming("en") ? " A language you use for the first time also downloads its word timing model: 0.4 GB for English, up to 3.9 GB for others." : "");
            StartButton.Content = missing.Count > 0 ? "Download and start" : "Make my song";
            StartButton.IsEnabled = _media != null;
        }

        protected override Func<SpeechJob, SpeechResult> Prepare()
        {
            SpeechOptions o = Options = Read();
            Kind = "song" + (o.Match != null ? "m" : "") + (o.Clean ? "c" : "");
            AppSettings.Set("songlook", o.Look);
            AppSettings.Set("songeffect", ((int)o.Effect).ToString(Util.Inv));
            AppSettings.Set("songnotes", o.Notes ? "1" : "0");
            AppSettings.Set("songcaps", o.Caps ? "1" : "0");
            AppSettings.Set("songclean", o.Clean ? "1" : "0");
            return job => job.Run(o);
        }

        protected override string Problem(SpeechResult result) { return result.Segments.Count == 0 ? "No words were found in this song." : null; }
    }

    public partial class MainWindow
    {
        private void MakeSong()
        {
            Pause();
            // A sound word like [door slams] isn't sung.
            List<SubLine> own = OnlySampleLine ? new List<SubLine>() : _doc.Lines.Where(l => !l.IsComment && l.End > l.Start && !SpeechJob.IsNoise(Util.StripTags(l.Text))).ToList();
            SongWindow w = new SongWindow(_mediaPath, own.Select(ToSegment).ToList()) { Owner = this, Length = _videoLength / 1000 };
            if (w.ShowDialog() != true) return;
            if (!string.Equals(_mediaPath, w.Options.Media, StringComparison.OrdinalIgnoreCase)) LoadVideo(w.Options.Media);
            ApplySpeech(w.Result, w.Options, own);
        }

        /// <summary>Gives the lines of a song their look, the word effect, the notes and the big letters. Returns a sentence about it.</summary>
        private string FinishSong(List<SubLine> lines, SpeechOptions o)
        {
            CrewPerson who = CrewPreset.People.FirstOrDefault(p => p.StyleName == o.Look);
            Preset preset = who != null ? null : Presets.Mine.Concat(Presets.All).FirstOrDefault(p => p.Name == o.Look);
            if (who != null) CrewPreset.Apply(_doc, lines, who, o.Effect);
            else if (preset != null) Presets.Apply(_doc, lines, preset, o.Effect);
            int skipped = 0;
            foreach (SubLine l in lines)
            {
                RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                if (r.Advanced) { skipped++; continue; }
                SetEffect(r, l.StyleObject, o.Effect);
                if (o.Notes) SetNotes(r, 0, r.Plain.Length, MusicNotes[0], l.Duration);
                l.Text = r.ToAss(l.StyleObject, l.Duration);
                if (o.Caps) Caps.Change(l, true, 0, -1, _doc.Language);
            }
            return "Your song is ready: " + lines.Count + (lines.Count == 1 ? " line" : " lines") + ", and each word lights up when it is sung. Press play!"
                + (skipped > 0 ? " " + skipped + (skipped == 1 ? " line uses" : " lines use") + " codes the buttons can't change." : "");
        }
    }
}
