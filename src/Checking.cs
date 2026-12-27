using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>Draws a yellow line under the words that speech to text wasn't sure about. It lies over the text box, so the text itself isn't changed.</summary>
    public class UnsureMarks : Adorner
    {
        private readonly Func<IEnumerable<Rect>> _where;
        private static readonly Pen Line = Make();

        private static Pen Make()
        {
            Pen p = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x2E)), 2.5) { DashStyle = new DashStyle(new[] { 0.1, 1.9 }, 0), DashCap = PenLineCap.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            p.Freeze();
            return p;
        }

        public UnsureMarks(UIElement over, Func<IEnumerable<Rect>> where) : base(over)
        {
            _where = where;
            IsHitTestVisible = false;
            ClipToBounds = true;
        }

        protected override void OnRender(DrawingContext dc)
        {
            foreach (Rect r in _where())
                if (r.Bottom > 2 && r.Bottom < ActualHeight + 4) dc.DrawLine(Line, new Point(r.Left + 1, r.Bottom + 0.5), new Point(Math.Max(r.Left + 2, r.Right - 1), r.Bottom + 0.5));
        }
    }

    // Going through the words that speech to text wasn't sure about, one after the other.
    public partial class MainWindow
    {
        private UnsureMarks _marks;
        /// <summary>True while the user goes through the words.</summary>
        private bool _checking;

        /// <summary>The words of a text that have letters. Notes and dashes are none.</summary>
        private static List<Match> RealWords(string plain) { return RichLine.WordMatches(plain).Where(m => m.Value.Any(char.IsLetterOrDigit)).ToList(); }

        private void WireChecking()
        {
            Get<Button>("CheckStartBtn").Click += delegate { _checking = true; NextCheck(null); };
            Get<Button>("CheckPlayBtn").Click += delegate { PlayCheck(); };
            Get<Button>("CheckRightBtn").Click += delegate { CheckDone(); };
            Get<Button>("CheckSkipBtn").Click += delegate { NextCheck(Current); };
            Get<Button>("CheckCloseBtn").Click += delegate
            {
                if (_checking) { _checking = false; ShowCheck(); return; }
                foreach (SubLine l in _doc.Lines) l.Unsure = null;
                Commit(null);
                LoadEditor();
                Status("The marks are gone. Ctrl+Z brings them back.");
            };
            Rich.PreviewMouseLeftButtonUp += (o, e) =>
            {
                // A click on a marked word asks about it.
                if (Current == null || Current.Unsure == null || _rich == null || !IsRichShown || !Rich.Selection.IsEmpty || Selected.Count != 1) return;
                TextPointer at = Rich.GetPositionFromPoint(e.GetPosition(Rich), false);
                if (at == null) return;
                AskAt(OffsetOf(at));
            };
            Rich.Loaded += delegate
            {
                AdornerLayer layer = _marks == null ? AdornerLayer.GetAdornerLayer(Rich) : null;
                if (layer == null) return;
                layer.Add(_marks = new UnsureMarks(Rich, UnsurePlaces));
            };
            Rich.LayoutUpdated += delegate { if (_marks != null && Current != null && Current.Unsure != null) { string now = string.Join(" ", UnsurePlaces().Select(r => r.ToString())); if (now != _markedAt) { _markedAt = now; _marks.InvalidateVisual(); } } };
        }

        private string _markedAt;
        /// <summary>The marked word that was clicked, and its subtitle.</summary>
        private int _askWord = -1;
        private SubLine _askLine;

        /// <summary>Asks about the marked word at a place in the text, if there is one.</summary>
        private void AskAt(int offset)
        {
            List<Match> words = RealWords(_rich.Plain);
            int i = words.FindIndex(m => m.Index <= offset && offset <= m.Index + m.Length);
            // A second click is for writing.
            if (i < 0 || !Current.UnsureWords.Contains(i) || (_checking && AskedWord(words.Count) == i)) return;
            _askWord = i;
            _askLine = Current;
            _checking = true;
            ShowCheckWord();
        }

        /// <summary>The number of the word that is asked about: the clicked one, or else the first with a mark. -1 when there is none.</summary>
        private int AskedWord(int count)
        {
            List<int> marked = Current.UnsureWords.Where(n => n < count).ToList();
            return _askLine == Current && marked.Contains(_askWord) ? _askWord : marked.DefaultIfEmpty(-1).First();
        }

        /// <summary>What the question can be answered with: a text for every answer, and who heard it.</summary>
        private List<Choice> Answers()
        {
            List<Choice> all = new List<Choice>();
            if (!_checking || Current == null || Current.Unsure == null || _rich == null) return all;
            List<Match> words = RealWords(_rich.Plain);
            List<WordMark> marks = WordMark.Read(Current.Unsure).Where(m => m.Word < words.Count).ToList();
            if (!IsWhole(Current, words.Count))
            {
                WordMark m = marks.FirstOrDefault(x => x.Word == AskedWord(words.Count));
                return m == null ? all : m.Choices;
            }
            // Most of the line is marked, so every whisper gets to say all of it.
            foreach (string by in marks.SelectMany(m => m.Choices).SelectMany(c => c.By).Distinct())
            {
                string text = Regex.Replace(string.Concat(PartsWith(words, marks, by)), @"\s+", " ").Trim();
                Choice same = all.FirstOrDefault(c => string.Equals(c.Text, text, StringComparison.CurrentCultureIgnoreCase));
                if (same != null) same.By.Add(by); else all.Add(new Choice { Text = text, By = new List<string> { by } });
            }
            return all;
        }

        /// <summary>The current text in pieces, with the words of one whisper in the place of the marked ones.</summary>
        private IEnumerable<string> PartsWith(List<Match> words, List<WordMark> marks, string by)
        {
            int at = 0;
            foreach (WordMark m in marks)
            {
                Choice c = m.Choices.FirstOrDefault(x => x.By.Contains(by));
                if (c == null) continue;
                Match w = words[m.Word];
                yield return _rich.Plain.Substring(at, w.Index - at) + Dressed(w.Value, c.Text);
                at = w.Index + w.Length;
            }
            yield return _rich.Plain.Substring(at);
        }

        /// <summary>A new word with the marks and the capitals of the old one: "flaps." and "clamps" make "clamps.".</summary>
        internal static string Dressed(string old, string with)
        {
            Match m = Regex.Match(old, @"^([^\p{L}\p{N}]*)(.*?)([^\p{L}\p{N}]*)$", RegexOptions.Singleline);
            if (with.Length == 0) return "";
            string bare = m.Groups[2].Value;
            if (Caps.IsOn(bare)) with = with.ToUpper();
            else if (bare.Length > 0 && char.IsUpper(bare[0]) && !char.IsUpper(with[0]) && bare != "I" && !bare.StartsWith("I'")) with = char.ToUpper(with[0]) + with.Substring(1);
            return m.Groups[1].Value + with + m.Groups[3].Value;
        }

        /// <summary>Puts what another whisper heard into the subtitle, and goes on with the next word.</summary>
        private void Pick(Choice c)
        {
            SubLine l = Current;
            if (l == null || l.Unsure == null || _rich == null) return;
            string before = _rich.Plain;
            List<Match> words = RealWords(before);
            List<WordMark> marks = WordMark.Read(l.Unsure).Where(m => m.Word < words.Count).ToList();
            bool whole = IsWhole(l, words.Count);
            int asked = AskedWord(words.Count);
            // From the back to the front, so that the places of the others stay right.
            foreach (WordMark m in marks.Where(m => whole ? m.Choices.Any(x => x.By.Contains(c.By[0])) : m.Word == asked).OrderByDescending(m => m.Word))
            {
                Match w = words[m.Word], bare = Regex.Match(w.Value, @"[\p{L}\p{N}](.*[\p{L}\p{N}])?", RegexOptions.Singleline);
                string with = whole ? m.Choices.First(x => x.By.Contains(c.By[0])).Text : c.Text;
                // Only the letters are swapped, because there can be a color right between them and the full stop.
                int done = with.Length == 0 ? new Finder(w.Value, true, false).Replace(l, "", w.Index) : new Finder(bare.Value, true, false).Replace(l, Dressed(bare.Value, with), w.Index + bare.Index);
                if (done == 0) { Status("This subtitle has codes inside of the word, so please write it yourself."); return; }
            }
            string after = RichLine.Parse(l.Text, l.StyleObject, l.Duration).Plain;
            if (whole) l.Unsure = null;
            else
            {
                // The marks behind it move when there are more words now, or fewer.
                int more = RealWords(after).Count - words.Count;
                l.Unsure = WordMark.Write(marks.Where(m => m.Word != asked).Select(m => new WordMark { Word = m.Word > asked ? m.Word + more : m.Word, Choices = m.Choices }));
            }
            _askWord = -1;
            Badges.Add("checked");
            Badges.Add("picked");
            LoadEditor();
            Commit(null);
            Preview.InvalidateVisual();
            if (l.Unsure != null) { ShowCheckWord(); PlayCheck(); } else NextCheck(l);
        }

        private void ShowAnswers()
        {
            WrapPanel row = Get<WrapPanel>("CheckChoices");
            List<Choice> all = Answers();
            row.Children.Clear();
            row.Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (all.Count == 0) return;
            TextBlock t = new TextBlock { Text = "Or did they say", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 4) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            row.Children.Add(t);
            foreach (Choice c in all)
            {
                Choice picked = c;
                StackPanel p = new StackPanel { Orientation = Orientation.Horizontal };
                TextBlock who = new TextBlock { Text = string.Join(", ", c.By), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0) };
                who.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
                p.Children.Add(new TextBlock { Text = c.Text.Length == 0 ? "nothing" : c.Text, FontWeight = FontWeights.SemiBold, FontStyle = c.Text.Length == 0 ? FontStyles.Italic : FontStyles.Normal, MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis });
                p.Children.Add(who);
                Button b = new Button { Content = p, Padding = new Thickness(10, 2, 10, 2), MinHeight = 26, Margin = new Thickness(0, 0, 6, 4), Focusable = false, Tag = c, ToolTip = c.Text.Length == 0 ? "Take the word away. This was heard by " + string.Join(" and ", c.By) + "." : "Write \"" + c.Text + "\" there. This was heard by " + string.Join(" and ", c.By) + "." };
                System.Windows.Automation.AutomationProperties.SetName(b, "Pick " + (c.Text.Length == 0 ? "nothing" : c.Text));
                b.Click += delegate { Pick(picked); };
                row.Children.Add(b);
            }
        }

        /// <summary>Where the marked words of the current subtitle are in the text box.</summary>
        private IEnumerable<Rect> UnsurePlaces()
        {
            SubLine l = Current;
            if (l == null || l.Unsure == null || _rich == null || !IsRichShown || Selected.Count != 1) yield break;
            List<Match> words = RealWords(_rich.Plain);
            foreach (int i in l.UnsureWords.Where(i => i < words.Count))
            {
                TextPointer a = PointerAt(words[i].Index), b = PointerAt(words[i].Index + words[i].Length);
                if (a == null || b == null) continue;
                Rect x = a.GetCharacterRect(LogicalDirection.Forward), y = b.GetCharacterRect(LogicalDirection.Backward);
                if (!x.IsEmpty && !y.IsEmpty && Math.Abs(x.Top - y.Top) < 3) yield return new Rect(new Point(x.Left, x.Top), new Point(Math.Max(x.Left + 3, y.Right), x.Bottom));
            }
        }

        /// <summary>The bar over the text box: how many words are left, or the word that is asked about.</summary>
        private void ShowCheck()
        {
            int left = _doc.Lines.Sum(l => Questions(l));
            FrameworkElement bar = Get<FrameworkElement>("CheckBar");
            bar.Visibility = left > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (left == 0) _checking = false;
            ShowAnswers();
            if (left == 0) { if (_marks != null) _marks.InvalidateVisual(); return; }
            string word = _checking ? CheckWord : null;
            bool between = _checking && word == null;
            Get<TextBlock>("CheckText").Text = between ? "Good! " + left + " left" : word != null ? "Is it \"" + word + "\"? " + left + " left" : left + (left == 1 ? " place" : " places") + " to check, where I wasn't sure if I heard it right";
            foreach (string b in new[] { "CheckPlayBtn", "CheckAgainBtn", "CheckRightBtn", "CheckSkipBtn" }) Get<Button>(b).Visibility = word != null ? Visibility.Visible : Visibility.Collapsed;
            if (between) Get<Button>("CheckSkipBtn").Visibility = Visibility.Visible;
            Get<Button>("CheckStartBtn").Visibility = word != null || between ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("CheckCloseBtn").ToolTip = _checking ? "Stop checking" : "Take all the marks away";
            if (_marks != null) _marks.InvalidateVisual();
        }

        /// <summary>True when most of a subtitle is marked. Then it is asked about as a whole.</summary>
        private static bool IsWhole(SubLine l, int words) { return l.UnsureWords.Count >= 3 && l.UnsureWords.Count * 10 >= words * 6; }

        /// <summary>How many questions a subtitle has.</summary>
        private static int Questions(SubLine l) { return l.Unsure == null ? 0 : IsWhole(l, RealWords(Util.StripTags(l.Text)).Count) ? 1 : l.UnsureWords.Count; }

        /// <summary>The first marked word of the current subtitle, or all of it.</summary>
        private string CheckWord
        {
            get
            {
                if (Current == null || Current.Unsure == null || _rich == null) return null;
                List<Match> words = RealWords(_rich.Plain);
                if (IsWhole(Current, words.Count)) return _rich.Plain.Replace('\n', ' ').Trim();
                int i = AskedWord(words.Count);
                return i < 0 ? null : words[i].Value.Trim('.', ',', '!', '?', '"', ':', ';');
            }
        }

        /// <summary>Goes to the next subtitle with a marked word, after the given one, selects the word and plays it.</summary>
        private void NextCheck(SubLine after)
        {
            List<SubLine> all = _doc.Lines.Where(l => l.Unsure != null).OrderBy(l => l.Start).ToList();
            if (all.Count == 0) { _checking = false; ShowCheck(); Status("Everything is checked!"); return; }
            SubLine next = after == null ? (Current != null && Current.Unsure != null ? Current : null) : all.FirstOrDefault(l => l.Start > after.Start || (l.Start == after.Start && l.Index > after.Index));
            _checking = true;
            Select(new[] { next ?? all[0] });
            ShowCheckWord();
            PlayCheck();
        }

        private void ShowCheckWord()
        {
            ShowCheck();
            if (Current == null || Current.Unsure == null || !IsRichShown || _rich == null) return;
            List<Match> words = RealWords(_rich.Plain);
            int i = AskedWord(words.Count);
            if (i < 0) return;
            // It is selected, so typing puts another word in its place.
            _loading = true;
            if (IsWhole(Current, words.Count)) Rich.Selection.Select(PointerAt(words[0].Index), PointerAt(words[words.Count - 1].Index + words[words.Count - 1].Length));
            else Rich.Selection.Select(PointerAt(words[i].Index), PointerAt(words[i].Index + words[i].Length));
            _loading = false;
            Rich.Focus();
        }

        /// <summary>Plays the word with a bit of what is around it.</summary>
        private void PlayCheck()
        {
            if (Current == null || Current.Unsure == null || _rich == null) return;
            List<Match> all = RichLine.WordMatches(_rich.Plain), words = RealWords(_rich.Plain);
            int i = AskedWord(words.Count);
            if (i < 0) return;
            List<WordTime> times = _rich.Timing(Current.Duration);
            int at = all.FindIndex(m => m.Index == words[i].Index);
            double from = Current.Start, to = Current.End;
            if (at >= 0 && at < times.Count && !IsWhole(Current, words.Count)) { from = Math.Max(0, Current.Start + times[at].Start * 10 - 900); to = Current.Start + times[at].End * 10 + 700; }
            if (_hasVideo || _tube != null) PlayPart(from, to);
        }

        /// <summary>The word is right: its mark goes away.</summary>
        private void CheckDone()
        {
            SubLine l = Current;
            if (l == null || l.Unsure == null) { NextCheck(l); return; }
            int count = _rich == null ? 0 : RealWords(_rich.Plain).Count, asked = _rich == null ? -1 : AskedWord(count);
            l.Unsure = _rich == null || asked < 0 || IsWhole(l, count) ? null : WordMark.Write(WordMark.Read(l.Unsure).Where(m => m.Word != asked));
            _askWord = -1;
            Badges.Add("checked");
            Commit("check");
            if (l.Unsure != null) { ShowCheckWord(); PlayCheck(); } else NextCheck(l);
        }

        /// <summary>Somebody wrote in a subtitle with marks. The words that are still the same keep theirs, the new ones are right.</summary>
        private static void KeepMarks(SubLine l, string before, string after)
        {
            if (l.Unsure == null || before == after) return;
            List<string> a = RealWords(before).Select(m => m.Value).ToList(), b = RealWords(after).Select(m => m.Value).ToList();
            int head = 0, tail = 0;
            while (head < a.Count && head < b.Count && a[head] == b[head]) head++;
            while (tail < a.Count - head && tail < b.Count - head && a[a.Count - 1 - tail] == b[b.Count - 1 - tail]) tail++;
            l.Unsure = WordMark.Write(WordMark.Read(l.Unsure).Where(m => m.Word < head || m.Word >= a.Count - tail).Select(m => new WordMark { Word = m.Word < head ? m.Word : m.Word + b.Count - a.Count, Choices = m.Choices }));
        }
    }
}
