using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace YTColorSubtitles
{
    /// <summary>Shows everything that is wrong in the file and asks what to repair.</summary>
    public class FixWindow : DarkWindow
    {
        private static readonly int[] Times = { 500, 700, 1000, 1500, 2000 };

        private readonly SubDoc _doc;
        private readonly List<SubLine> _selected;
        private readonly double _videoEnd;
        private readonly Speller _speller;
        private readonly Dictionary<string, CheckBox> _ticks = new Dictionary<string, CheckBox>();
        private readonly Dictionary<string, TextBlock> _counts = new Dictionary<string, TextBlock>();
        private readonly TextBlock _note = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 10, 0, 0) };
        private readonly ComboBox _time = new ComboBox { Width = 116, Margin = new Thickness(8, 0, 0, 0) }, _which = new ComboBox { Margin = new Thickness(0, 0, 0, 12) };
        private readonly Button _fix = new Button { MinWidth = 96, IsDefault = true };

        /// <summary>What was found, with the choices of the user.</summary>
        public FixPlan Plan { get; private set; }

        /// <param name="selected">The selected subtitles, or null when that makes no difference.</param>
        /// <param name="spelling">The language for the spell checker, or null.</param>
        public FixWindow(SubDoc doc, List<SubLine> selected, double videoEnd, string spelling)
        {
            _doc = doc;
            _selected = selected;
            _videoEnd = videoEnd;
            _speller = Speller.For(spelling);
            Title = "Fix";
            Width = 480; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            StackPanel root = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
            _which.Items.Add("In all " + doc.Lines.Count(l => !l.IsComment) + " subtitles");
            if (selected != null)
            {
                _which.Items.Add("Only in the " + selected.Count + " selected ones");
                root.Children.Add(_which);
            }
            _which.SelectedIndex = 0;
            AutomationProperties.SetName(_which, "Which subtitles");

            foreach (int ms in Times) _time.Items.Add(Util.Num(ms / 1000.0) + (ms == 1000 ? " second" : " seconds"));
            int kept = Util.ParseInt(AppSettings.Get("shortest", "1000"), 1000);
            _time.SelectedIndex = Math.Max(0, Array.IndexOf(Times, Times.OrderBy(t => Math.Abs(t - kept)).First()));
            AutomationProperties.SetName(_time, "Shortest time");

            Plan = new FixPlan(doc, null, videoEnd, _speller);
            root.Children.Add(Row("overlaps", "Take overlaps away", null));
            root.Children.Add(Row("short", "Keep short ones on screen for", _time));
            root.Children.Add(Row("gaps", "Close tiny gaps", null));
            root.Children.Add(Row("extra", "Throw out empty ones and doubles", null));
            root.Children.Add(Row("long", "Put long ones in two rows", null));
            root.Children.Add(Row("spaces", Plan.IsEnglish ? "Repair spaces, and \"i\" that should be \"I\"" : "Repair spaces", null));
            root.Children.Add(Row("dark", "Make dark karaoke words easier to read", null));
            TextBlock then = new TextBlock { Text = "Then show me these, so I can choose", Margin = new Thickness(0, 12, 0, 4) };
            then.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            root.Children.Add(then);
            DockPanel words = Row("words", "Words that look wrong", null);
            words.Visibility = _speller == null ? Visibility.Collapsed : Visibility.Visible;
            root.Children.Add(words);
            root.Children.Add(Row("fast", "Too fast to read", null));
            root.Children.Add(Row("sight", "People that look the same to colorblind people", null));
            _note.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            root.Children.Add(_note);

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            Button close = new Button { Content = "Close", MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            _fix.SetResourceReference(StyleProperty, "Primary");
            buttons.Children.Add(_fix);
            buttons.Children.Add(close);
            root.Children.Add(buttons);
            Content = root;

            _time.SelectionChanged += delegate { Refresh(); };
            _which.SelectionChanged += delegate { Plan = new FixPlan(_doc, _which.SelectedIndex == 1 ? _selected : null, _videoEnd, _speller); Refresh(); };
            close.Click += delegate { Close(); };
            _fix.Click += delegate
            {
                AppSettings.Set("shortest", Times[_time.SelectedIndex].ToString(Util.Inv));
                AppSettings.Set("fixoff", string.Join("|", _ticks.Where(t => t.Value.IsChecked != true).Select(t => t.Key)));
                Refresh();
                try { DialogResult = true; }
                catch (InvalidOperationException) { Close(); }
            };
            Refresh();
        }

        private DockPanel Row(string key, string text, ComboBox more)
        {
            DockPanel d = new DockPanel { MinHeight = 34 };
            TextBlock count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 70, TextAlignment = TextAlignment.Right };
            count.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            DockPanel.SetDock(count, Dock.Right);
            d.Children.Add(count);
            CheckBox tick = new CheckBox { Content = text, IsChecked = !AppSettings.Get("fixoff", "").Split('|').Contains(key), VerticalAlignment = VerticalAlignment.Center };
            tick.Click += delegate { Refresh(); };
            StackPanel what = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            what.Children.Add(tick);
            if (more != null) what.Children.Add(more);
            d.Children.Add(what);
            _ticks[key] = tick;
            _counts[key] = count;
            return d;
        }

        private bool On(string key) { return _ticks[key].IsChecked == true; }

        private void Found(string key, int n)
        {
            _counts[key].Text = n <= 0 ? "none" : n + " found";
            _counts[key].SetResourceReference(TextBlock.ForegroundProperty, n <= 0 ? "Dim" : "Text");
        }

        /// <summary>Counts the problems again, and what the chosen repairs would do.</summary>
        private void Refresh()
        {
            FixPlan p = Plan;
            p.Overlaps = On("overlaps"); p.Short = On("short"); p.Gaps = On("gaps"); p.Extra = On("extra"); p.Long = On("long"); p.Spaces = On("spaces"); p.Dark = On("dark"); p.Words = On("words"); p.Fast = On("fast"); p.Sight = On("sight");
            p.Shortest = Times[_time.SelectedIndex];
            p.PlanTimes();
            Found("overlaps", p.Timing.OverlapsFound);
            Found("short", p.Timing.ShortFound);
            Found("gaps", p.Timing.GapsFound);
            Found("extra", p.ExtraLines.Count);
            Found("long", p.LongLines.Count);
            Found("spaces", p.UntidyLines.Count);
            Found("dark", p.DarkLines.Count);
            Found("words", p.WordsFound);
            Found("fast", p.FastLines.Count);
            Found("sight", p.SightFound);
            int n = p.Changes;
            _fix.IsEnabled = n > 0 || p.Shows;
            _fix.Content = n > 0 ? "Fix " + n + (n == 1 ? " subtitle" : " subtitles") : p.Shows ? "Show me" : "Fix";
            _note.Text = p.AllGood ? "Everything looks good. There is nothing to fix!"
                : (p.Short && p.Timing.StillShort > 0 ? p.Timing.StillShort + (p.Timing.StillShort == 1 ? " subtitle stays" : " subtitles stay") + " short, because the next one starts right after it. " : "")
                    + "Your colors, looks and karaoke stay, and one Ctrl+Z brings everything back.";
        }
    }

    public partial class MainWindow
    {
        private void FixAll()
        {
            Pause();
            List<SubLine> some = Selected.Where(l => !l.IsComment).ToList();
            FixWindow w = new FixWindow(_doc, some.Count > 1 && some.Count < _doc.Lines.Count(l => !l.IsComment) ? some : null, _videoLength, SpellTag) { Owner = this };
            if (w.ShowDialog() == true) ApplyFix(w.Plan);
        }

        /// <summary>Repairs the file. All of it together is one undo step, also the words that are chosen afterwards.</summary>
        public void ApplyFix(FixPlan p)
        {
            int steps = _undo.Count;
            SubLine here = Current;
            _restoring = true;
            Repair(_doc, p);
            _restoring = false;
            SortLines();
            Select(here != null && _doc.Lines.Contains(here) ? new[] { here } : _doc.Lines.Take(1));
            Commit(null);
            if (Current != null) ShowLine(Current);

            int words = p.Words && p.WordsFound > 0 ? CheckSpelling() : 0, colors = p.Sight && p.SightFound > 0 ? CheckSight() : 0;
            while (_undo.Count > steps + 1) _undo.Pop();

            int all = 0;
            List<string> did = new List<string>();
            Action<bool, int, string, string> add = (on, n, one, many) => { if (on && n > 0) { did.Add(n + " " + (n == 1 ? one : many)); all += n; } };
            add(p.Overlaps, p.Timing.OverlapsFound, "overlap", "overlaps");
            add(p.Short, p.Timing.ShortFound - p.Timing.StillShort, "short subtitle", "short subtitles");
            add(p.Gaps, p.Timing.GapsFound, "tiny gap", "tiny gaps");
            add(p.Extra, p.ExtraLines.Count, "empty or double one", "empty or double ones");
            add(p.Long, p.LongLines.Count, "long one", "long ones");
            add(p.Spaces, p.UntidyLines.Count, "with odd spaces", "with odd spaces");
            add(p.Dark, p.DarkLines.Count, "too dark one", "too dark ones");
            add(true, words, "wrong word", "wrong words");
            add(true, colors, "color", "colors");
            // A longer message would not fit at the bottom of the window.
            string text = did.Count == 0 ? "" : "Fixed " + (did.Count > 3 ? all + " problems" : did.Count == 1 ? did[0] : string.Join(", ", did.Take(did.Count - 1)) + " and " + did.Last()) + ". Ctrl+Z brings everything back.";
            List<SubLine> fast = p.Fast ? p.FastLines.Where(_doc.Lines.Contains).ToList() : new List<SubLine>();
            if (fast.Count > 0)
            {
                Select(fast);
                text += (text.Length > 0 ? " " : "") + fast.Count + (fast.Count == 1 ? " subtitle is" : " subtitles are") + " too fast to read and selected now.";
            }
            Status(text);
        }

        /// <summary>Does what a plan says, in any file.</summary>
        internal static void Repair(SubDoc doc, FixPlan p)
        {
            if (p.Extra && p.ExtraLines.Count > 0)
            {
                foreach (SubLine l in p.ExtraLines) doc.Lines.Remove(l);
                doc.Renumber();
            }
            foreach (KeyValuePair<SubLine, long[]> c in p.Times)
            {
                SubLine l = c.Key;
                RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                long oldStart = l.Start, oldLength = l.Duration;
                l.Start = c.Value[0];
                l.End = c.Value[1];
                RewriteWords(l, r, oldStart, oldLength);
            }
            if (p.Spaces)
                foreach (SubLine l in p.UntidyLines) Rewrite(l, r => TextFix.Tidy(r, p.IsEnglish, p.Marks, l.Duration));
            if (p.Long)
                foreach (SubLine l in p.LongLines) Rewrite(l, r => TextFix.Replace(r, TextFix.Wrap(r.Plain)));
            if (p.Dark)
                foreach (SubLine l in p.DarkLines) Rewrite(l, r => CrewPreset.Brighten(r, l.StyleObject));
        }

        internal static void Rewrite(SubLine l, Action<RichLine> change)
        {
            RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            change(r);
            l.Text = r.ToAss(l.StyleObject, l.Duration);
        }
    }
}
