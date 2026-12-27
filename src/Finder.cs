using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace YTColorSubtitles
{
    /// <summary>One place where the text was found.</summary>
    public class Hit
    {
        public SubLine Line;
        /// <summary>Where it is in the plain text of the line.</summary>
        public int At, Length;
    }

    /// <summary>
    /// Finds and replaces words in subtitles. It looks at the text that people read, never at the codes in it,
    /// so "red" isn't found in a color. What is replaced keeps its colors, and the other words keep their times.
    /// </summary>
    public class Finder
    {
        /// <summary>How many letters have to be changed, added or taken away to make one word into another.</summary>
        public static int Distance(string a, string b)
        {
            int[] row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                int corner = row[0];
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int up = row[j];
                    row[j] = Math.Min(Math.Min(up, row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                    corner = up;
                }
            }
            return row[b.Length];
        }

        private readonly Regex _find;
        private readonly bool _exact;

        public Finder(string what, bool matchCase, bool wholeWords)
        {
            _exact = matchCase;
            // A space also finds a new row, because the words are read as one sentence.
            string p = string.Join(@"\s+", Regex.Split(what, @"\s+").Select(Regex.Escape));
            if (wholeWords) p = @"(?<![\p{L}\p{N}_])" + p + @"(?![\p{L}\p{N}_])";
            _find = new Regex(p, matchCase ? RegexOptions.CultureInvariant : RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        }

        private static string Plain(SubLine l) { return RichLine.Parse(l.Text, l.StyleObject, l.Duration).Plain; }

        private IEnumerable<Match> In(string plain) { return _find.Matches(plain).Cast<Match>().Where(m => m.Length > 0); }

        public List<Hit> All(IEnumerable<SubLine> lines)
        {
            List<Hit> hits = new List<Hit>();
            foreach (SubLine l in lines)
            {
                // Most lines don't have it. This finds that out without taking them apart.
                if (l.Text.IndexOf('{') < 0 && l.Text.IndexOf('\\') < 0 && !_find.IsMatch(l.Text)) continue;
                foreach (Match m in In(Plain(l))) hits.Add(new Hit { Line = l, At = m.Index, Length = m.Length });
            }
            return hits;
        }

        /// <summary>
        /// Replaces the text in one line: everywhere, or only at one place. Returns how often.
        /// </summary>
        public int Replace(SubLine l, string with, int onlyAt = -1)
        {
            SubStyle st = l.StyleObject;
            RichLine r = RichLine.Parse(l.Text, st, l.Duration);
            string was = r.Plain;
            List<Match> found = In(was).Where(m => onlyAt < 0 || m.Index == onlyAt).ToList();
            if (found.Count == 0) return 0;
            with = Util.SafeText(with);
            if (r.Advanced) return ReplaceBetweenCodes(l, found, with);

            List<RunFmt> looks = r.Runs.SelectMany(run => Enumerable.Repeat(run, run.T.Length)).ToList(), runs = new List<RunFmt>();
            int at = 0;
            foreach (Match m in found)
            {
                for (; at < m.Index; at++) runs.Add(looks[at].With(was[at].ToString()));
                string text = Fit(m.Value, with);
                // Every new letter looks like the one that was at the same place, which also keeps a rainbow a rainbow.
                for (int i = 0; i < text.Length; i++) runs.Add(looks[m.Index + i * m.Length / text.Length].With(text[i].ToString()));
                at = m.Index + m.Length;
            }
            for (; at < was.Length; at++) runs.Add(looks[at].With(was[at].ToString()));
            if (runs.Count == 0) runs.Add(looks[0].With(""));
            r.Runs = runs;
            r.Merge();
            // A word taken out completely leaves two spaces behind.
            if (with.Trim().Length == 0) Tighten(r);
            r.Retime(was, l.Duration);
            l.Text = r.ToAss(st, l.Duration);
            return found.Count;
        }

        /// <summary>Writes the new text the way the old one was written: with a capital, or all in capitals. A choice of capitals in the new text wins.</summary>
        private string Fit(string old, string with)
        {
            string s = with;
            if (!_exact && s.Any(char.IsLetter) && !s.Any(char.IsUpper))
            {
                List<char> letters = old.Where(char.IsLetter).ToList();
                if (letters.Count > 1 && letters.All(char.IsUpper)) s = s.ToUpperInvariant();
                else if (letters.Count > 0 && char.IsUpper(letters[0]))
                {
                    int i = s.ToList().FindIndex(char.IsLetter);
                    s = s.Substring(0, i) + char.ToUpperInvariant(s[i]) + s.Substring(i + 1);
                }
            }
            // The new row stays between the words.
            if (old.IndexOf('\n') >= 0)
            {
                int space = s.IndexOf(' ');
                if (space >= 0) s = s.Substring(0, space) + "\n" + s.Substring(space + 1);
            }
            return s;
        }

        private static void Tighten(RichLine r)
        {
            char before = ' ';
            foreach (RunFmt run in r.Runs)
            {
                List<char> keep = new List<char>();
                foreach (char c in run.T)
                {
                    if (c == ' ' && (before == ' ' || before == '\n')) continue;
                    keep.Add(c);
                    before = c;
                }
                run.T = new string(keep.ToArray());
            }
            RunFmt last = r.Runs.LastOrDefault(x => x.T.Length > 0);
            if (last != null) last.T = last.T.TrimEnd(' ');
            r.Merge();
        }

        /// <summary>For lines with codes the buttons can't show: only the text between the codes is changed. Words with a code in the middle stay.</summary>
        private int ReplaceBetweenCodes(SubLine l, List<Match> found, string with)
        {
            // The place in the line of every letter of the plain text.
            List<int> places = new List<int>();
            string s = l.Text;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '{') { int end = s.IndexOf('}', i); if (end > 0) { i = end; continue; } }
                places.Add(i);
                if (s[i] == '\\' && i + 1 < s.Length && "Nnh".IndexOf(s[i + 1]) >= 0) i++;
            }
            int done = 0;
            foreach (Match m in found.AsEnumerable().Reverse())
            {
                if (m.Index + m.Length > places.Count) continue;
                int from = places[m.Index], to = places[m.Index + m.Length - 1] + 1;
                if (to - from != m.Length) continue;
                s = s.Substring(0, from) + Fit(m.Value, with) + s.Substring(to);
                done++;
            }
            if (done > 0) l.Text = s;
            return done;
        }
    }
}
