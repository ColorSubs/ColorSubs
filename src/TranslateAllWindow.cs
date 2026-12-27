using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace YTColorSubtitles
{
    /// <summary>What to translate into many languages, and where the files go.</summary>
    public class ManyLanguages
    {
        public SubDoc Source;
        /// <summary>The name of the files, before the language.</summary>
        public string Name;
        public string Folder;
        public List<string> Languages;
        public bool YouTube = true, Edit = true;
        /// <summary>They go to the browser afterwards, so there have to be files for YouTube.</summary>
        public bool Send;
        /// <summary>What to translate. Titles without subtitles are for somebody whose subtitles are on YouTube already.</summary>
        public bool Subtitles = true, Page;
        /// <summary>Lets the user write the title and the description.</summary>
        public Action<Window> EditPage;

        public string YouTubeFolder { get { return YouTube && Edit ? Path.Combine(Folder, "For YouTube") : Folder; } }
        public string EditFolder { get { return YouTube && Edit ? Path.Combine(Folder, "To edit") : Folder; } }

        /// <summary>A name that Windows allows for a file.</summary>
        public static string SafeName(string s)
        {
            string r = Regex.Replace(new string((s ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c).ToArray()), " {2,}", " ").Trim().TrimEnd('.');
            return r.Length == 0 ? "My subtitles" : r.Length > 90 ? r.Substring(0, 90).Trim() : r;
        }

        public string FileOf(string language) { return SafeName(Name) + " (" + Translation.NameOf(language) + ")"; }

        /// <summary>The lines that have something to translate.</summary>
        public static List<SubLine> LinesOf(SubDoc d) { return d.Lines.Where(l => !l.IsComment && Util.StripTags(l.Text).Trim().Length > 0).ToList(); }

        /// <summary>Writes the files of one language. The subtitles that are open don't change.</summary>
        public void Write(string language, List<string> answers)
        {
            SubDoc d = SubDoc.ParseAss(Source.ToAss());
            List<SubLine> lines = LinesOf(d);
            Translation t = new Translation(lines);
            foreach (SubLine l in lines) l.Original = RichLine.Parse(l.Text, l.StyleObject, l.Duration).Plain;
            t.Apply(answers, language);
            d.Language = language;
            if (Edit)
            {
                Directory.CreateDirectory(EditFolder);
                File.WriteAllText(Path.Combine(EditFolder, FileOf(language) + ".ass"), d.ToAss(), new UTF8Encoding(true));
            }
            if (YouTube)
            {
                Directory.CreateDirectory(YouTubeFolder);
                YouTubeConverter.Export(YouTubeConverter.Prepare(d, d.Lines), Path.Combine(YouTubeFolder, FileOf(language) + ".ytt"));
            }
        }
    }

    /// <summary>Translates the subtitles into all languages and puts them in a folder.</summary>
    public class TranslateAllWindow : WorkWindow<int>
    {
        // The languages that most people on YouTube read.
        private static readonly string[] Big = "es pt fr de it ru ja ko zh zh_Hant ar hi id tr vi pl nl th uk fil sv no da fi is cs ro hu el he ms bn".Split(' ');
        private readonly ManyLanguages _what;
        private readonly string _from;
        private readonly TextBox _folder = new TextBox();
        private readonly List<CheckBox> _ticks = new List<CheckBox>();
        private readonly CheckBox _youtube = new CheckBox { Content = "Files for YouTube, with your colors (.ytt)", Margin = new Thickness(0, 8, 0, 2) }, _edit = new CheckBox { Content = "Files to open here again (.ass)", Margin = new Thickness(0, 6, 0, 2) };
        private readonly TextBlock _count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        private Stopwatch _clock;
        private int _done;

        public ManyLanguages What { get { return _what; } }
        /// <summary>The languages that are ready. It has some in it even when somebody stopped the work.</summary>
        public readonly List<string> Ready = new List<string>();
        /// <summary>Title and description in the languages that are ready.</summary>
        public readonly Dictionary<string, VideoPage> Pages = new Dictionary<string, VideoPage>();
        private readonly CheckBox _subs = new CheckBox { Content = "The subtitles", IsChecked = true, Margin = new Thickness(0, 0, 0, 4) }, _page = new CheckBox { Content = "The title and the description of the video", VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _write = new Button { Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3), MinHeight = 26 };

        public TranslateAllWindow(ManyLanguages what) : base("Translate to all languages", 560)
        {
            _what = what;
            _from = what.Source.Language;
            DockPanel top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            StackPanel choose = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (KeyValuePair<string, Func<string, bool>> c in new Dictionary<string, Func<string, bool>> { { "All", x => true }, { "The big ones", x => Big.Contains(x) }, { "None", x => false } })
            {
                Func<string, bool> want = c.Value;
                Button b = new Button { Content = c.Key, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3), MinHeight = 26 };
                b.Click += delegate { foreach (CheckBox t in _ticks) t.IsChecked = want((string)t.Tag); Refresh(); };
                choose.Children.Add(b);
            }
            DockPanel.SetDock(choose, Dock.Right);
            top.Children.Add(choose);
            top.Children.Add(_count);
            Form.Children.Add(top);

            UniformGrid grid = new UniformGrid { Columns = 3 };
            string off = AppSettings.Get("languagesoff", "");
            foreach (string l in Translation.Languages)
            {
                string code = l.Substring(0, l.IndexOf(' '));
                // The language it is in already needs no translation.
                if (code == _from) continue;
                CheckBox t = new CheckBox { Content = l.Substring(code.Length + 1), Tag = code, IsChecked = !off.Split(' ').Contains(code), Margin = new Thickness(0, 3, 4, 3), HorizontalAlignment = HorizontalAlignment.Left };
                t.Click += delegate { Refresh(); };
                _ticks.Add(t);
                grid.Children.Add(t);
            }
            Form.Children.Add(new ScrollViewer { Content = grid, MaxHeight = 250, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(0, 0, 0, 10) });

            DockPanel page = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(_write, Dock.Right);
            page.Children.Add(_write);
            page.Children.Add(_page);
            Form.Children.Add(_subs);
            Form.Children.Add(page);
            _subs.IsChecked = what.Subtitles;
            _page.IsChecked = !VideoPage.Of(what.Source).IsEmpty;
            _subs.Click += delegate { Refresh(); };
            _page.Click += delegate { if (_page.IsChecked == true && VideoPage.Of(_what.Source).IsEmpty) Write(); Refresh(); };
            _write.Click += delegate { Write(); Refresh(); };

            Form.Children.Add(new TextBlock { Text = "Put them in this folder", Margin = new Thickness(0, 0, 0, 5) });
            _folder.Text = what.Folder;
            AutomationProperties.SetName(_folder, "Put them in this folder");
            Button pick = new Button { Content = "Choose folder", Margin = new Thickness(6, 0, 0, 0) };
            DockPanel row = new DockPanel();
            DockPanel.SetDock(pick, Dock.Right);
            row.Children.Add(pick);
            row.Children.Add(_folder);
            Form.Children.Add(row);
            _youtube.IsChecked = what.Send || AppSettings.Get("languagesytt", "1") == "1";
            if (what.Send) _youtube.Visibility = Visibility.Collapsed;
            _edit.IsChecked = AppSettings.Get("languagesass", "1") == "1";
            Form.Children.Add(_youtube);
            Form.Children.Add(_edit);
            pick.Click += delegate
            {
                string f = FolderPicker.Show(this, Lang.T("Choose where the translations go"), _folder.Text);
                if (f != null) _folder.Text = Path.Combine(f, Path.GetFileName(_what.Folder));
            };
            foreach (CheckBox c in new[] { _youtube, _edit }) c.Click += delegate { Refresh(); };
            _folder.TextChanged += delegate { Refresh(); };
            Refresh();
        }

        private void Write()
        {
            if (_what.EditPage != null) _what.EditPage(this);
            _page.IsChecked = !VideoPage.Of(_what.Source).IsEmpty;
        }

        private List<string> Chosen { get { return _ticks.Where(t => t.IsChecked == true).Select(t => (string)t.Tag).ToList(); } }

        private void Refresh()
        {
            int n = Chosen.Count;
            _count.Text = n + " of " + _ticks.Count + " languages";
            bool page = !VideoPage.Of(_what.Source).IsEmpty, subs = _subs.IsChecked == true;
            _write.Content = page ? "Change them" : "Write them";
            // Without a title there is only one thing to translate, and nothing to choose.
            _subs.Visibility = page ? Visibility.Visible : Visibility.Collapsed;
            if (!page) subs = true;
            _youtube.IsEnabled = _edit.IsEnabled = subs;
            List<string> missing = Translator.Missing();
            Note.Text = "It works on your own PC, so many languages take a while. You can stop at any time, and the finished ones stay." + (missing.Count > 0 ? " The first start downloads " + string.Join(" and ", missing) + "." : "")
                + " A computer translation has mistakes, most of all in small languages.";
            StartButton.Content = (missing.Count > 0 ? "Download and translate" : "Translate") + (n > 0 ? " to " + n + (n == 1 ? " language" : " languages") : "");
            StartButton.IsEnabled = n > 0 && (subs ? _youtube.IsChecked == true || _edit.IsChecked == true : _page.IsChecked == true) && _folder.Text.Trim().Length > 0;
        }

        protected override Func<SpeechJob, int> Prepare()
        {
            string folder;
            try
            {
                folder = Path.GetFullPath(_folder.Text.Trim().Trim('"'));
                Directory.CreateDirectory(folder);
            }
            catch (Exception ex) { State.Text = "This folder can't be used. " + ex.Message; return null; }
            _what.Folder = folder;
            _what.Languages = Chosen;
            _what.YouTube = _youtube.IsChecked == true;
            _what.Edit = _edit.IsChecked == true;
            VideoPage page = VideoPage.Of(_what.Source);
            _what.Page = _page.IsChecked == true && !page.IsEmpty;
            _what.Subtitles = page.IsEmpty || _subs.IsChecked == true;
            AppSettings.Set("languagesoff", string.Join(" ", _ticks.Where(t => t.IsChecked != true).Select(t => (string)t.Tag)));
            if (!_what.Send) AppSettings.Set("languagesytt", _what.YouTube ? "1" : "0");
            AppSettings.Set("languagesass", _what.Edit ? "1" : "0");
            _clock = Stopwatch.StartNew();
            _done = 0;
            Ready.Clear();
            Pages.Clear();
            // Written in the language with the most readers first, so stopping early leaves the best ones.
            List<string> order = _what.Languages.OrderBy(l => { int i = Array.IndexOf(Big, l); return i < 0 ? 999 : i; }).ToList(), texts = _what.Subtitles ? new Translation(ManyLanguages.LinesOf(_what.Source)).Requests : new List<string>();
            PageTranslation around = _what.Page ? new PageTranslation(page, _what.Source.Lines.Select(Names.Of).Where(n => n != null).Distinct().ToList()) : null;
            int own = texts.Count;
            if (around != null) texts = texts.Concat(around.Requests).ToList();
            return job => job.TranslateAll(texts, order, (language, answers) =>
            {
                if (_what.Subtitles) _what.Write(language, answers.Take(own).ToList());
                if (around != null)
                {
                    lock (Ready) Pages[language] = around.Apply(answers.Skip(own).ToList(), language);
                    File.WriteAllText(Path.Combine(_what.Folder, "Titles and descriptions.txt"), VideoPage.ToRead(Pages), new UTF8Encoding(true));
                }
                lock (Ready) Ready.Add(language);
                _done++;
                TimeSpan left = TimeSpan.FromSeconds(_clock.Elapsed.TotalSeconds / _done * (order.Count - _done));
                Dispatcher.BeginInvoke(new Action(() => Note.Text = "Ready: " + Translation.NameOf(language) + " and " + (_done - 1) + " before it. "
                    + (_done == order.Count ? "" : left.TotalMinutes < 1.5 ? "About a minute left." : left.TotalMinutes < 90 ? "About " + Math.Round(left.TotalMinutes) + " minutes left." : "About " + Math.Round(left.TotalHours, 1).ToString(Util.Inv) + " hours left.")));
            });
        }
    }

    public partial class MainWindow
    {
        /// <summary>Asks for the languages and translates. Returns the window, which knows what is ready.</summary>
        private TranslateAllWindow TranslateMany(bool send, bool subtitles = true)
        {
            ManyLanguages what = new ManyLanguages { Source = SubDoc.ParseAss(_doc.ToAss()), Name = DefaultName, Send = send, Subtitles = subtitles };
            what.EditPage = owner => EditPage(owner, what.Source, false);
            what.Folder = Path.Combine(SaveFolder(), ManyLanguages.SafeName(DefaultName) + " - all languages");
            TranslateAllWindow w = new TranslateAllWindow(what) { Owner = this };
            w.ShowDialog();
            int n = w.Ready.Count;
            if (n == 0) return w;
            Badges.Best("languages", n);
            Status(n + (n == 1 ? " translation is" : " translations are") + " in " + what.Folder);
            return w;
        }

        private void TranslateToAll()
        {
            TranslateAllWindow w = TranslateMany(false);
            ManyLanguages what = w.What;
            int n = w.Ready.Count;
            if (n == 0) return;
            int r = Dialog.Show(this, n == 1 ? "1 translation is ready" : n + " translations are ready", "They are in the folder \"" + Path.GetFileName(what.Folder) + "\"." +
                (what.YouTube && what.Subtitles ? "\n\nIn YouTube Studio, open Subtitles and pick your video. Click Add language, then Add, Upload file and With timing, and choose the file of that language." : "") + (w.Done ? "" : "\n\nThe other languages weren't finished."), what.YouTube || !what.Subtitles ? new[] { "Open folder", "Straight to YouTube", "Done" } : new[] { "Open folder", "Done" });
            if (r == 0) Process.Start("explorer.exe", "\"" + what.Folder + "\"");
            if (r == 1 && (what.YouTube || !what.Subtitles))
            {
                List<Parcel> all = new List<Parcel>();
                List<string> files = new List<string>();
                if (what.Subtitles) AddLanguages(w, all, files);
                SendFiles(all, files, "", w.Pages);
            }
        }
    }
}
