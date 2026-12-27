using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>How the words of a line appear. The order matches the list in the window.</summary>
    public enum KaraokeMode { None, WordByWord, Highlight, CurrentWord, SmoothFade, GlowWord, BoxWord, PopWord, Glitch }

    /// <summary>When a word is said or sung, in 1/100 s from the start of its line.</summary>
    public struct WordTime
    {
        public int Start, End;
        public WordTime(int start, int end) { Start = start; End = end; }
    }

    /// <summary>The word times and word effects of a line.</summary>
    public partial class RichLine
    {
        public KaraokeMode Karaoke;
        public Color Unsung = Color.FromRgb(140, 140, 140);
        public Color Sung = Color.FromRgb(255, 230, 0);

        /// <summary>Real word times, for example from speech to text. Null means the words are spread evenly over the line.</summary>
        public List<WordTime> Words;

        // Chinese and Japanese are written without spaces, so there every character counts as a word.
        private const string Cjk = "\u3040-\u30FF\u3400-\u9FFF\uF900-\uFAFF";
        private const string CjkMarks = "\u3001-\u303F\uFF01-\uFF0F\uFF1A-\uFF20";
        private static readonly Regex WordRegex = new Regex("[" + Cjk + "][" + CjkMarks + "]*|[^\\s" + Cjk + "]+");
        private static readonly string[] EffectNames = { "now", "fade", "glow", "box", "pop" };

        /// <summary>The words of a text, without the spaces around them.</summary>
        public static List<Match> WordMatches(string plain) { return WordRegex.Matches(plain).Cast<Match>().ToList(); }

        /// <summary>True for the effects YTSubConverter has no code for. Expand() writes those as timed changes.</summary>
        public bool NeedsExpansion { get { return Karaoke >= KaraokeMode.CurrentWord && Karaoke <= KaraokeMode.PopWord; } }

        // ---------------------------------------------------------------- Word times

        /// <summary>Word start positions and their length in 1/100 s, spread over the first 80% of the line.</summary>
        public static Dictionary<int, int> KaraokeMarks(string plain, long durationMs)
        {
            Dictionary<int, int> marks = new Dictionary<int, int>();
            List<Match> words = WordMatches(plain);
            double total = words.Sum(m => m.Length + 2);
            double cs = durationMs / 10.0 * 0.8, sum = 0;
            int done = 0;
            for (int i = 0; i < words.Count; i++)
            {
                sum += words[i].Length + 2;
                int until = (int)Math.Round(cs * sum / total);
                marks[i == 0 ? 0 : words[i].Index] = Math.Max(1, until - done);
                done = until;
            }
            return marks;
        }

        /// <summary>The time of every word: the real ones when known, otherwise an even spread.</summary>
        public List<WordTime> Timing(long durationMs)
        {
            if (Words != null && Words.Count == WordMatches(Plain).Count) return Words;
            List<WordTime> list = new List<WordTime>();
            int at = 0;
            foreach (KeyValuePair<int, int> m in KaraokeMarks(Plain, durationMs).OrderBy(k => k.Key))
            {
                list.Add(new WordTime(at, at + m.Value));
                at += m.Value;
            }
            return list;
        }

        /// <summary>Puts word times in order and gives every word at least 1/100 s.</summary>
        public void TidyWords()
        {
            if (Words == null) return;
            int cursor = 0;
            for (int i = 0; i < Words.Count; i++)
            {
                int start = Math.Max(cursor, Words[i].Start), end = Math.Max(start + 1, Words[i].End);
                Words[i] = new WordTime(start, end);
                cursor = end;
            }
        }

        /// <summary>Keeps the words where they are in the video when the start of the line moves by this much.</summary>
        public void ShiftWords(long startMovedMs)
        {
            if (Words == null || startMovedMs == 0) return;
            int d = (int)Math.Round(startMovedMs / 10.0);
            Words = Words.Select(w => new WordTime(w.Start - d, w.End - d)).ToList();
            TidyWords();
        }

        /// <summary>Carries word times over to edited text: words that stayed keep their time, new ones share the room between them.</summary>
        public void Retime(string oldPlain, long durationMs)
        {
            if (Words == null) return;
            List<string> was = WordMatches(oldPlain).Select(m => m.Value).ToList(), now = WordMatches(Plain).Select(m => m.Value).ToList();
            if (was.Count != Words.Count || now.Count == 0) { Words = null; return; }
            if (was.Count == now.Count) return;
            int head = 0, tail = 0;
            while (head < was.Count && head < now.Count && was[head] == now[head]) head++;
            while (tail < was.Count - head && tail < now.Count - head && was[was.Count - 1 - tail] == now[now.Count - 1 - tail]) tail++;
            int gone = was.Count - head - tail, fresh = now.Count - head - tail;
            List<WordTime> result = Words.Take(head).ToList(), after = Words.Skip(was.Count - tail).ToList();
            if (fresh > 0)
            {
                int from = gone > 0 ? Words[head].Start : head > 0 ? Words[head - 1].End : 0;
                int to = gone > 0 ? Words[head + gone - 1].End : tail > 0 ? after[0].Start : Math.Max(from, (int)(durationMs / 10));
                if (gone == 0 && head > 0) to = Math.Min(to, from + fresh * 40);
                if (to - from < fresh * 10 && head > 0)
                {
                    // No room between the neighbors, so the word before gives up its second half.
                    WordTime p = result[head - 1];
                    from = (p.Start + p.End) / 2;
                    result[head - 1] = new WordTime(p.Start, Math.Max(p.Start + 1, from));
                    to = Math.Max(to, from + 1);
                }
                for (int i = 0; i < fresh; i++)
                    result.Add(new WordTime(from + (to - from) * i / fresh, from + (to - from) * (i + 1) / fresh));
            }
            result.AddRange(after);
            Words = result;
            TidyWords();
        }

        // ---------------------------------------------------------------- Dashes

        private static readonly Regex DashRegex = new Regex(@"^\s*[-\u2013\u2014]\s*(?=\S)");

        /// <summary>True when the text starts with a dash, which shows that somebody else starts talking.</summary>
        public static bool HasDash(string plain) { return DashRegex.IsMatch(plain); }

        /// <summary>Puts a dash in front of the line, or takes it away. Word times stay with their words.</summary>
        public void SetDash(bool on, long durationMs)
        {
            string was = Plain;
            if (on == HasDash(was) || was.Trim().Length == 0) return;
            if (on)
            {
                RunFmt first = Runs.First(r => r.T.Trim().Length > 0);
                first.T = "- " + first.T.TrimStart();
            }
            else foreach (RunFmt r in Slice(0, DashRegex.Match(was).Length)) r.T = "";
            Merge();
            Retime(was, durationMs);
        }

        /// <summary>For every line, true when another person starts there. Unknown people don't count.</summary>
        public static List<bool> NewPerson(IEnumerable<int> who)
        {
            List<bool> result = new List<bool>();
            int last = -1;
            foreach (int w in who)
            {
                result.Add(w >= 0 && w != last);
                if (w >= 0) last = w;
            }
            return result;
        }

        // ---------------------------------------------------------------- Reading and writing the codes

        /// <summary>Works out the word effect from the codes Parse() found. Returns false when the buttons can't show them.</summary>
        private bool ReadEffect(List<KeyValuePair<int, int>> marks, string effect, string stored, Color? secondary, int? secondaryAlpha, long durationMs)
        {
            if (effect != null)
            {
                int n = Array.IndexOf(EffectNames, effect);
                if (n < 0 || secondary != null || secondaryAlpha != null) return false;
                Karaoke = KaraokeMode.CurrentWord + n;
                return marks.Count == 0 || ReadMarks(marks, durationMs);
            }
            // A line whose text was deleted still has its effect, only without words.
            if (marks.Count > 0 || (secondaryAlpha != null && WordMatches(Plain).Count == 0))
            {
                if (secondaryAlpha == 0 && secondary == null) Karaoke = KaraokeMode.WordByWord;
                else if (secondaryAlpha == 255 && secondary != null)
                {
                    bool glitch = Extra.RemoveAll(e => e.Equals("\\ytktGlitch", StringComparison.OrdinalIgnoreCase)) > 0;
                    Karaoke = glitch ? KaraokeMode.Glitch : KaraokeMode.Highlight;
                    Unsung = secondary.Value;
                }
                else return false;
                return ReadMarks(marks, durationMs);
            }
            if (secondary != null || secondaryAlpha != null) return false;
            if (stored != null)
            {
                // Pairs of "pause length" for a line that has word times but no word effect right now.
                int[] v = stored.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => Util.ParseInt(x, 0)).ToArray();
                if (v.Length > 0 && v.Length == 2 * WordMatches(Plain).Count)
                {
                    Words = new List<WordTime>();
                    int t = 0;
                    for (int i = 0; i < v.Length; i += 2)
                    {
                        Words.Add(new WordTime(t + v[i], t + v[i] + v[i + 1]));
                        t += v[i] + v[i + 1];
                    }
                    TidyWords();
                }
            }
            return true;
        }

        /// <summary>Turns \k codes into word times. Two in a row at one spot are a pause and then the word. Returns false when they don't sit on whole words.</summary>
        private bool ReadMarks(List<KeyValuePair<int, int>> marks, long durationMs)
        {
            List<Match> words = WordMatches(Plain);
            List<WordTime> times = new List<WordTime>();
            int t = 0;
            for (int i = 0; i < marks.Count; i++)
            {
                int pos = marks[i].Key, len = marks[i].Value;
                if (len <= 0) return false;
                if (i == marks.Count - 1 || marks[i + 1].Key != pos)
                {
                    if (times.Count >= words.Count || pos != (times.Count == 0 ? 0 : words[times.Count].Index)) return false;
                    times.Add(new WordTime(t, t + len));
                }
                t += len;
            }
            if (times.Count != words.Count) return false;
            List<WordTime> auto = Timing(durationMs);
            bool even = marks.Count == words.Count;
            for (int i = 0; i < times.Count && even; i++) even = Math.Abs(times[i].End - times[i].Start - (auto[i].End - auto[i].Start)) <= 1;
            if (!even) Words = times;
            return true;
        }

        /// <summary>Adds the codes of the word effect to the line codes and returns the \k codes by text position.</summary>
        private Dictionary<int, string> WriteEffect(StringBuilder head, long durationMs)
        {
            Dictionary<int, string> marks = new Dictionary<int, string>();
            List<WordTime> times = Timing(durationMs);
            int cursor = 0;
            if (Karaoke != KaraokeMode.None)
            {
                List<Match> words = WordMatches(Plain);
                for (int i = 0; i < words.Count; i++)
                {
                    string pause = times[i].Start > cursor ? "\\k" + (times[i].Start - cursor).ToString(Util.Inv) + "}{" : "";
                    marks[i == 0 ? 0 : words[i].Index] = pause + "\\k" + (times[i].End - times[i].Start).ToString(Util.Inv);
                    cursor = times[i].End;
                }
                if (Karaoke == KaraokeMode.WordByWord) head.Append("\\2a&HFF&");
                else if (NeedsExpansion) head.Append("\\ytword(").Append(EffectNames[Karaoke - KaraokeMode.CurrentWord]).Append(",").Append(Util.TagColor(Sung)).Append(")");
                else head.Append("\\2c").Append(Util.TagColor(Unsung)).Append("\\2a&H00&").Append(Karaoke == KaraokeMode.Glitch ? "\\ytktGlitch" : "");
            }
            else if (Words != null && Words.Count > 0 && ReferenceEquals(times, Words))
            {
                // No effect right now, but the times are worth keeping for when one is picked.
                List<string> v = new List<string>();
                foreach (WordTime w in Words)
                {
                    v.Add((w.Start - cursor).ToString(Util.Inv));
                    v.Add((w.End - w.Start).ToString(Util.Inv));
                    cursor = w.End;
                }
                head.Append("\\ytwords(").Append(string.Join(" ", v)).Append(")");
            }
            return marks;
        }

        // ---------------------------------------------------------------- Effects for YouTube

        /// <summary>
        /// Writes the word effects as timed color and size changes, which YTSubConverter turns into YouTube captions.
        /// "use" is the style the line needs for that: its own, or a copy with an outline or a box added.
        /// </summary>
        public string Expand(SubStyle st, long durationMs, out SubStyle use)
        {
            Merge();
            use = st;
            Color hi = Util.Solid(Sung), edge = st.EdgeColor;
            if (Karaoke == KaraokeMode.GlowWord && (st.Edge & EdgeType.Glow) == 0)
            {
                // The outline has to exist all the time. On a box it gets the color of the box, so only the glowing word shows it.
                if (st.Edge == EdgeType.None) edge = st.HasBox ? Util.Solid(st.BoxColor) : Colors.Black;
                use = st.Clone();
                use.SetLook(st.Edge | EdgeType.Glow, edge, st.HasBox, st.BoxColor);
            }
            else if (Karaoke == KaraokeMode.BoxWord && !st.HasBox)
            {
                use = st.Clone();
                use.SetLook(st.Edge, st.EdgeColor, true, Color.FromArgb(0, hi.R, hi.G, hi.B));
            }

            List<Match> words = WordMatches(Plain);
            List<Change[]> changes = Changes((int)durationMs);
            RunFmt styleLook = new RunFmt();
            StringBuilder sb = new StringBuilder("{").Append(LineCodes()).Append('}');
            int at = 0, w = 0;
            foreach (RunFmt run in Runs)
            {
                for (int i = 0; i < run.T.Length;)
                {
                    int pos = at + i;
                    while (w < words.Count && pos >= words[w].Index + words[w].Length) w++;
                    bool inWord = w < words.Count && pos >= words[w].Index;
                    int stop = inWord ? words[w].Index + words[w].Length : w < words.Count ? words[w].Index : int.MaxValue;
                    int len = Math.Min(run.T.Length - i, stop - pos);
                    // Every piece starts from the plain style, so one word's changes never leak into the next.
                    sb.Append("{\\r");
                    AppendLook(sb, styleLook, run, use);
                    // Popping words change size by themselves.
                    if (Grow && Karaoke != KaraokeMode.PopWord) sb.Append(GrowCode(st));
                    if (inWord) AppendChanges(sb, run, use, edge, hi, changes[w][0], changes[w][1], (int)durationMs);
                    else if (ShiftTo != null) sb.Append("\\t(\\c").Append(Util.TagColor(ShiftTo.Value)).Append(")");
                    sb.Append('}');
                    for (int j = 0; j < len; j++) AppendChar(sb, run.T[i + j]);
                    i += len;
                }
                at += run.T.Length;
            }
            return sb.ToString();
        }

        /// <summary>A gradual change, in ms from the start of the line.</summary>
        private class Change
        {
            public int From, To;
            public bool CanGrow;
        }

        /// <summary>When every word lights up [0] and goes back to normal [1], which is null when the line ends first.</summary>
        private List<Change[]> Changes(int length)
        {
            // Changes last at least 1/10 s: YouTube captions change at most 30 times a second, and shorter steps could fall between two of them.
            bool soft = Karaoke == KaraokeMode.SmoothFade;
            List<WordTime> times = Timing(length);
            List<Change[]> words = new List<Change[]>();
            for (int w = 0; w < times.Count; w++)
            {
                int on = Math.Max(0, times[w].Start * 10 - 40), onEnd = on + (soft ? 200 : 100);
                int next = w + 1 < times.Count ? times[w + 1].Start * 10 - 40 : int.MaxValue, end = times[w].End * 10 + 40;
                // Short pauses between words are bridged, so the highlight glides along instead of blinking.
                int off = Math.Max(onEnd, next < end + 400 ? next : end);
                words.Add(new[]
                {
                    new Change { From = on, To = onEnd, CanGrow = off >= length },
                    off < length ? new Change { From = off, To = off + (soft ? 600 : 100), CanGrow = true } : null
                });
            }

            // YTSubConverter works through changes in groups, and forgets the last step of a group when the next group starts within
            // one frame of it: a word would stay lit, a fade would stop halfway. So changes that nearly touch are made to overlap.
            const int Near = 100, Overlap = 50, ChromaMs = 270;
            List<Change> all = words.SelectMany(x => x).Where(c => c != null).ToList();
            if (FadeIn > 0) all.Add(new Change { From = 0, To = FadeIn });
            if (Grow && Karaoke != KaraokeMode.PopWord) all.Add(new Change { From = 0, To = 450 });
            if (FadeOut > 0) all.Add(new Change { From = length - FadeOut, To = length });
            if (Chroma) { all.Add(new Change { From = 0, To = ChromaMs }); all.Add(new Change { From = length - ChromaMs, To = length }); }
            all = all.OrderBy(c => c.From).ToList();
            int start = 0;
            for (int i = 1; i < all.Count; i++)
            {
                List<Change> group = all.GetRange(start, i - start);
                int until = group.Max(c => c.To);
                if (all[i].From >= until + Near) { start = i; continue; }
                if (all[i].From < until) continue;
                Change grow = group.Where(c => c.CanGrow).OrderBy(c => c.To).LastOrDefault();
                if (grow != null) grow.To = all[i].From + Overlap;
                else all[i].From = Math.Max(0, until - Overlap);
            }
            return words;
        }

        private void AppendChanges(StringBuilder t, RunFmt run, SubStyle st, Color edge, Color hi, Change start, Change stop, int length)
        {
            int on = start.From, onEnd = start.To, off = stop == null ? length : stop.From, offEnd = stop == null ? length : stop.To;
            Action<int, int, string> change = (a, b, what) => t.AppendFormat(Util.Inv, "\\t({0},{1},{2})", a, b, what);

            Color text = run.Text ?? st.Primary, lit = hi;
            bool recolor = Karaoke == KaraokeMode.CurrentWord || Karaoke == KaraokeMode.SmoothFade || Karaoke == KaraokeMode.PopWord;
            if (Karaoke == KaraokeMode.BoxWord)
            {
                // Light text on a light box can't be read, so the word turns dark (or light) while it is boxed.
                recolor = Math.Abs(Util.Luma(text) - Util.Luma(hi)) < 0.45;
                lit = Util.Luma(hi) > 0.5 ? Colors.Black : Colors.White;
            }
            Func<int, string> normal = ms =>
            {
                if (ShiftTo == null) return "\\c" + Util.TagColor(text);
                double f = Math.Max(0, Math.Min(1, ms / (double)Math.Max(1, length)));
                Color s = ShiftTo.Value;
                return "\\c" + Util.TagColor(Color.FromRgb((byte)(text.R + (s.R - text.R) * f), (byte)(text.G + (s.G - text.G) * f), (byte)(text.B + (s.B - text.B) * f)));
            };
            if (recolor)
            {
                if (ShiftTo != null && on >= 100) change(0, on, normal(on));
                change(on, onEnd, "\\c" + Util.TagColor(lit));
                if (off < length) change(off, offEnd, normal(offEnd));
                if (ShiftTo != null && offEnd + 100 < length) change(offEnd - 50, length, normal(length));
            }
            else if (ShiftTo != null) t.Append("\\t(").Append(normal(length)).Append(")");

            if (Karaoke == KaraokeMode.GlowWord)
            {
                string code = st.HasBox ? "\\4c" : "\\3c";
                change(on, onEnd, code + Util.TagColor(hi));
                if (off < length) change(off, offEnd, code + Util.TagColor(run.Edge ?? edge));
            }
            else if (Karaoke == KaraokeMode.BoxWord)
            {
                // A dark outline around the now dark text would smear it, so the outline takes the color of the box meanwhile.
                Color box = run.Box ?? st.Outline;
                bool hide = recolor && st.Edge != EdgeType.None;
                change(on, onEnd, "\\3c" + Util.TagColor(hi) + "\\3a&H00&" + (hide ? "\\4c" + Util.TagColor(hi) : ""));
                if (off < length) change(off, offEnd, "\\3c" + Util.TagColor(box.A == 0 ? hi : box) + "\\3a" + Util.TagAlpha(box.A) + (hide ? "\\4c" + Util.TagColor(run.Edge ?? st.EdgeColor) : ""));
            }
            else if (Karaoke == KaraokeMode.PopWord)
            {
                double size = run.Size ?? st.Size;
                change(on, onEnd, "\\fs" + Util.Num(size * 1.25));
                if (off < length) change(off, offEnd, "\\fs" + Util.Num(size));
            }
        }
    }
}
