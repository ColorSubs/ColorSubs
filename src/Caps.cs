using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Documents;
using System.Windows.Input;

namespace YTColorSubtitles
{
    /// <summary>ALL CAPS and back. The number of letters never changes, so colors and word times stay where they are.</summary>
    public static class Caps
    {
        // What the text was before, to bring it back exactly. Only until the app is closed.
        private static readonly Dictionary<string, string> Before = new Dictionary<string, string>();

        private static CultureInfo Culture(string language)
        {
            // Turkish has two kinds of i, for example.
            try { return language == null ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(language.Replace('_', '-')); }
            catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
        }

        /// <summary>True when a text is in capitals. One letter, like in "I", says nothing.</summary>
        public static bool IsOn(string text)
        {
            List<char> letters = (text ?? "").Where(c => char.IsLetter(c) && char.ToUpperInvariant(c) != char.ToLowerInvariant(c)).ToList();
            return letters.Count >= 2 && letters.All(char.IsUpper);
        }

        public static string On(string text, string language)
        {
            CultureInfo c = Culture(language);
            string up = new string(text.Select(x => char.ToUpper(x, c)).ToArray());
            if (up != text)
            {
                if (Before.Count > 5000) Before.Clear();
                Before[up] = text;
            }
            return up;
        }

        /// <summary>The text from before, or normal writing with a capital at the start of each sentence and in known names.</summary>
        public static string Off(string text, string language)
        {
            string was;
            if (Before.TryGetValue(text, out was)) return was;
            char[] s = text.Select(x => char.ToLower(x, Culture(language))).ToArray();
            foreach (Match m in Regex.Matches(text, "(?:^|[\\.\\?!\u2026][\"'\u201D\u2019\\)]*\\s+)[^\\p{L}]*(\\p{L})")) s[m.Groups[1].Index] = text[m.Groups[1].Index];
            string low = new string(s);
            if (language == null || language.StartsWith("en")) low = Regex.Replace(low, "(?<![\\p{L}'\u2019])i(?=$|[^\\p{L}])", "I");
            foreach (string name in Names.All.Select(n => n.Name))
                low = Regex.Replace(low, @"(?<!\p{L})" + Regex.Escape(name) + @"(?!\p{L})", name, RegexOptions.IgnoreCase);
            return low.Length == text.Length ? low : new string(s);
        }

        /// <summary>Changes a part of a line, or all of it when "to" is less than 0.</summary>
        public static void Change(SubLine l, bool on, int from, int to, string language)
        {
            SubStyle st = l.StyleObject;
            RichLine r = RichLine.Parse(l.Text, st, l.Duration);
            string plain = r.Plain;
            if (to < 0) { from = 0; to = plain.Length; }
            to = Math.Min(to, plain.Length);
            if (from >= to) return;
            string part = plain.Substring(from, to - from), changed = on ? On(part, language) : Off(part, language);
            if (changed == part) return;
            plain = plain.Substring(0, from) + changed + plain.Substring(to);
            if (r.Advanced) { l.Text = BetweenCodes(l.Text, plain); return; }
            int at = 0;
            foreach (RunFmt run in r.Runs) { run.T = plain.Substring(at, run.T.Length); at += run.T.Length; }
            l.Text = r.ToAss(st, l.Duration);
        }

        /// <summary>For lines with codes of their own: only the letters between the codes change.</summary>
        private static string BetweenCodes(string ass, string plain)
        {
            char[] s = ass.ToCharArray();
            int n = 0;
            for (int i = 0; i < s.Length && n < plain.Length; i++)
            {
                if (s[i] == '{') { int end = ass.IndexOf('}', i); if (end > 0) { i = end; continue; } }
                if (s[i] == '\\' && i + 1 < s.Length && "Nnh".IndexOf(s[i + 1]) >= 0) { i++; n++; continue; }
                s[i] = plain[n++];
            }
            return new string(s);
        }
    }

    // The AA button.
    public partial class MainWindow
    {
        /// <summary>True after AA was switched on for a subtitle that has no text yet.</summary>
        private bool _capsWanted;

        private void WireCaps()
        {
            CapsBtn.Click += delegate { ToggleCaps(); };
            Rich.PreviewTextInput += (o, e) =>
            {
                if (CapsBtn.IsChecked != true || string.IsNullOrEmpty(e.Text)) return;
                string up = Caps.On(e.Text, _doc.Language);
                if (up == e.Text) return;
                // The big letter takes the place of the typed one, with the same color.
                Rich.Selection.Text = up;
                Rich.CaretPosition = Rich.Selection.End;
                e.Handled = true;
            };
            List.SelectionChanged += delegate { _capsWanted = false; };
        }

        private System.Windows.Controls.Primitives.ToggleButton CapsBtn { get { return Get<System.Windows.Controls.Primitives.ToggleButton>("CapsBtn"); } }

        /// <summary>The text the button is about: the selected words, or all of the subtitle.</summary>
        private string CapsText
        {
            get
            {
                int a, b;
                if (_rich == null) return "";
                string s = _rich.Plain;
                return SelectionRange(out a, out b) ? s.Substring(Math.Min(a, s.Length), Math.Min(b, s.Length) - Math.Min(a, s.Length)) : s;
            }
        }

        private void ShowCaps()
        {
            string s = CapsText;
            CapsBtn.IsChecked = s.Count(char.IsLetter) < 2 ? _capsWanted : Caps.IsOn(s);
        }

        private void ToggleCaps()
        {
            if (Current == null) return;
            int a = 0, b = -1, caret = IsRichShown ? OffsetOf(Rich.CaretPosition) : 0;
            bool part = SelectionRange(out a, out b);
            if (!part) { a = 0; b = -1; }
            List<SubLine> lines = Selected;
            // With several selected, the first click makes all of them big, also when some already are.
            bool on = part ? !Caps.IsOn(CapsText) : lines.Any(l => { string s = Util.StripTags(l.Text); return s.Count(char.IsLetter) > 1 && !Caps.IsOn(s); });
            if (!part && lines.Count == 1 && CapsText.Count(char.IsLetter) < 2) on = _capsWanted = !_capsWanted;
            else _capsWanted = on;
            foreach (SubLine l in lines) Caps.Change(l, on, a, b, _doc.Language);
            LoadEditor();
            if (IsRichShown)
            {
                _loading = true;
                if (part) Rich.Selection.Select(PointerAt(a), PointerAt(b)); else Rich.CaretPosition = PointerAt(caret);
                _loading = false;
            }
            ShowFormatState();
            Commit(null);
        }
    }
}
