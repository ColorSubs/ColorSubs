using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace YTColorSubtitles
{
    /// <summary>Finds and repairs small mistakes in the text of subtitles. Colors and word times stay with their words.</summary>
    public static class TextFix
    {
        /// <summary>A longer row doesn't fit well on the video. A line of a song with its two notes does.</summary>
        public const int LongRow = 50;
        /// <summary>More letters in a second than this are too fast for most people.</summary>
        private const double TooFast = 25;

        private static readonly Regex Around = new Regex(@"^[ \t]+|[ \t]+\z|(?<=\n)[ \t]+|[ \t]+(?=\n)"), Many = new Regex(@"(?<=[ \t])[ \t]+");
        private static readonly Regex BeforeMark = new Regex("(?<=[\\p{L}\\p{N}])[ \\t]+(?=,(?!\\d)|[.!?](?:[\\s\"'\u201D\u2019]|\\z))"), AfterMark = new Regex(@"(?<=\p{L}[,!?])(?=\p{L})");
        private static readonly Regex SmallI = new Regex("(?<![\\p{L}\\p{N}'\u2019.])i(?=\\z|[\\s,!?\u2026]|\\.(?!\\p{L})|['\u2019](?:m|ll|ve|d)\\b|-[iI]\\b)");
        private static readonly HashSet<string> English = new HashSet<string>(("the you and is it that this my me we he she they are was were do don't not what who why how of in on for with have has can can't will just like so but no yes oh am i i'm " +
            "it's you're there here all your be know go get to a").Split(' '));

        /// <summary>True when a text is probably English, for files where nobody said which language it is.</summary>
        public static bool LooksEnglish(IEnumerable<string> texts)
        {
            List<string> words = texts.Take(300).SelectMany(t => Regex.Matches(t.ToLowerInvariant().Replace('\u2019', '\''), @"[\p{L}']+").Cast<Match>().Select(m => m.Value)).ToList();
            return words.Count > 0 && words.Count(English.Contains) * 4 >= words.Count;
        }

        /// <summary>One small change: at this place, so many letters go and this text comes instead. False when nothing is wrong.</summary>
        private static bool Next(string s, bool english, bool marks, out int at, out int cut, out string put)
        {
            put = "";
            foreach (Regex r in new[] { Around, Many, marks ? BeforeMark : null, AfterMark, english ? SmallI : null })
            {
                Match m = r == null ? Match.Empty : r.Match(s);
                if (!m.Success) continue;
                at = m.Index;
                cut = m.Length;
                if (r == AfterMark) put = " ";
                if (r == SmallI) put = "I";
                return true;
            }
            at = cut = 0;
            return false;
        }

        /// <summary>True when Tidy() would change something.</summary>
        public static bool IsUntidy(string plain, bool english, bool marks)
        {
            int at, cut;
            string put;
            return plain.Trim().Length > 0 && Next(plain, english, marks, out at, out cut, out put);
        }

        /// <summary>
        /// Repairs spaces, and an "i" that should be "I". "marks" also takes the space in front of . , ! and ? away, which belongs there in French.
        /// </summary>
        public static void Tidy(RichLine r, bool english, bool marks, long durationMs)
        {
            int at, cut;
            string put, was = r.Plain;
            for (int i = 0; i < 500 && was.Trim().Length > 0 && Next(was, english, marks, out at, out cut, out put); i++)
            {
                if (cut == 0) r.Slice(at - 1, at)[0].T += put;
                else
                {
                    List<RunFmt> gone = r.Slice(at, at + cut);
                    foreach (RunFmt g in gone) g.T = "";
                    gone[0].T = put;
                }
                r.Merge();
                // One change at a time, so all the other words keep their times.
                r.Retime(was, durationMs);
                was = r.Plain;
            }
        }

        /// <summary>The text with long rows cut in two or more. It has the same number of letters, because only spaces become new rows.</summary>
        public static string Wrap(string plain)
        {
            string[] rows = plain.Split('\n');
            if (rows.All(x => x.Length <= LongRow)) return plain;
            // A dash is another person, who needs an own row.
            return rows.Length > 1 && rows.Any(RichLine.HasDash) ? string.Join("\n", rows.Select(Balance)) : Balance(plain.Replace('\n', ' '));
        }

        private static string Balance(string s)
        {
            if (s.Length <= LongRow) return s;
            int count = (s.Length + LongRow - 1) / LongRow, last = 0;
            char[] c = s.ToCharArray();
            for (int left = count; left > 1; left--)
            {
                double middle = last + (s.Length - last) / (double)left;
                // The end of a sentence or a comma is a nice place, when it is near.
                int at = Enumerable.Range(last + 1, Math.Max(0, s.Length - last - 2)).Where(i => s[i] == ' ' && s[i - 1] != '-').Select(i => new { i, far = Math.Abs(i - middle) - (".,!?".IndexOf(s[i - 1]) >= 0 && i - last <= LongRow ? 10 : 0) })
                    .OrderBy(x => x.far).Select(x => x.i).DefaultIfEmpty(-1).First();
                if (at < 0) break;
                c[at] = '\n';
                last = at + 1;
            }
            return new string(c);
        }

        /// <summary>Puts a text of the same length into the runs, so every letter keeps its look.</summary>
        public static void Replace(RichLine r, string plain)
        {
            int at = 0;
            foreach (RunFmt run in r.Runs) { run.T = plain.Substring(at, run.T.Length); at += run.T.Length; }
        }

        public static bool IsTooFast(string plain, long durationMs) { return plain.Length >= 12 && durationMs > 0 && plain.Length * 1000.0 / durationMs > TooFast; }

        /// <summary>Lines without text, and lines that are there twice at the same time and look the same.</summary>
        public static List<SubLine> Extra(IEnumerable<SubLine> lines)
        {
            List<SubLine> all = lines.Where(l => !l.IsComment).OrderBy(l => l.Start).ThenByDescending(l => l.End).ToList();
            List<SubLine> gone = all.Where(l => Util.StripTags(l.Text).Replace("\\N", " ").Replace("\\n", " ").Replace("\\h", " ").Trim().Length == 0).ToList();
            foreach (IGrouping<string, SubLine> same in all.Except(gone).GroupBy(l => l.Style + "\n" + l.Text))
            {
                SubLine stays = null;
                foreach (SubLine l in same)
                    if (stays != null && l.Start < stays.End && l.End <= stays.End) gone.Add(l); else stays = l;
            }
            return gone;
        }
    }

    /// <summary>Everything that is wrong in a file, and what to do about it.</summary>
    public class FixPlan
    {
        public bool Overlaps = true, Short = true, Gaps = true, Extra = true, Long = true, Spaces = true, Dark = true, Words = true, Fast = true, Sight = true;
        public int Shortest = 1000;

        /// <summary>The lines with a problem. The ones that are too fast are counted with their new times.</summary>
        public readonly List<SubLine> ExtraLines, LongLines = new List<SubLine>(), UntidyLines = new List<SubLine>(), DarkLines = new List<SubLine>();
        public readonly List<SubLine> FastLines = new List<SubLine>();
        /// <summary>How many different words the spell checker doesn't know, or -1 when there is no spell checker.</summary>
        public readonly int WordsFound = -1;
        /// <summary>How many people have a color that colorblind people mix up with somebody else's.</summary>
        public readonly int SightFound;
        public readonly bool IsEnglish, Marks;
        public TimingFix Timing { get; private set; }
        public Dictionary<SubLine, long[]> Times { get; private set; }

        private readonly List<SubLine> _all;
        private readonly ICollection<SubLine> _only;
        private readonly double _videoEnd;
        private readonly Dictionary<SubLine, string> _readable = new Dictionary<SubLine, string>();

        /// <param name="only">The lines that may change, or null for all of them.</param>
        public FixPlan(SubDoc doc, ICollection<SubLine> only, double videoEnd, Speller speller)
        {
            _all = doc.Lines.Where(l => !l.IsComment).ToList();
            _only = only;
            _videoEnd = videoEnd;
            Func<SubLine, bool> may = l => only == null || only.Contains(l);
            ExtraLines = TextFix.Extra(_all).Where(may).ToList();
            List<SubLine> texts = _all.Where(may).Except(ExtraLines).ToList();
            string language = doc.Language;
            IsEnglish = language != null ? language.StartsWith("en") : TextFix.LooksEnglish(_all.Select(l => Util.StripTags(l.Text).Replace("\\N", " ")));
            Marks = IsEnglish || (language != null && !language.StartsWith("fr"));
            foreach (SubLine l in texts)
            {
                RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                string plain = r.Plain;
                // Nobody can change how fast somebody sings.
                if (r.Karaoke == KaraokeMode.None) _readable[l] = plain;
                if (r.Advanced) continue;
                if (TextFix.IsUntidy(plain, IsEnglish, Marks)) UntidyLines.Add(l);
                if (CrewPreset.IsTooDark(r, l.StyleObject)) DarkLines.Add(l);
                // The rows of people in the Color Crew look have no room for a second row.
                if (!r.HasMove && CrewPreset.PersonOf(l.StyleObject) == null && TextFix.Wrap(plain) != plain) LongLines.Add(l);
            }
            if (speller != null) WordsFound = speller.Wrong(texts).Count();
            // It takes at least two people, so a few selected subtitles can't tell.
            if (only == null) SightFound = ColorSight.Check(doc).Count(p => p.SameAs.Count > 0);
            PlanTimes();
        }

        /// <summary>Has to be called again when a choice changes.</summary>
        public void PlanTimes()
        {
            Timing = new TimingFix { Overlaps = Overlaps, Short = Short, Gaps = Gaps, Shortest = Shortest, VideoEnd = _videoEnd };
            Times = Timing.Plan(Extra ? _all.Except(ExtraLines) : _all, _only);
            FastLines.Clear();
            foreach (KeyValuePair<SubLine, string> p in _readable)
            {
                long[] t;
                if (TextFix.IsTooFast(p.Value, Times.TryGetValue(p.Key, out t) ? t[1] - t[0] : p.Key.Duration)) FastLines.Add(p.Key);
            }
        }

        /// <summary>How many subtitles the chosen repairs change.</summary>
        public int Changes
        {
            get { return Times.Keys.Concat(Extra ? ExtraLines : new List<SubLine>()).Concat(Long ? LongLines : new List<SubLine>()).Concat(Spaces ? UntidyLines : new List<SubLine>()).Concat(Dark ? DarkLines : new List<SubLine>()).Distinct().Count(); }
        }

        /// <summary>True when there is something to show after that.</summary>
        public bool Shows { get { return (Words && WordsFound > 0) || (Fast && FastLines.Count > 0) || (Sight && SightFound > 0); } }

        public bool AllGood { get { return Timing.OverlapsFound + Timing.ShortFound + Timing.GapsFound + ExtraLines.Count + LongLines.Count + UntidyLines.Count + DarkLines.Count + FastLines.Count + SightFound + Math.Max(0, WordsFound) == 0; } }
    }
}
