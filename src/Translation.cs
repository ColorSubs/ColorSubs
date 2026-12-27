using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>
    /// Puts subtitles into another language and keeps their colors, effects and times.
    /// The translator works best with one whole sentence at a time, but subtitles cut sentences into lines. So lines that belong
    /// together are joined first, and the translation is dealt out over the same lines again.
    /// </summary>
    public class Translation
    {
        /// <summary>The languages to choose from, with the code the translator has for them. It knows more, but not all of them well.</summary>
        public static readonly string[] Languages =
        {
            "af Afrikaans", "sq Albanian", "am Amharic", "ar Arabic", "hy Armenian", "az Azerbaijani", "eu Basque", "be Belarusian", "bn Bengali", "bs Bosnian", "bg Bulgarian", "my Burmese",
            "ca Catalan", "ceb Cebuano", "zh Chinese (simplified)", "zh_Hant Chinese (traditional)", "hr Croatian", "cs Czech", "da Danish", "nl Dutch", "en English", "eo Esperanto", "et Estonian",
            "fo Faroese", "fil Filipino", "fi Finnish", "fr French", "gl Galician", "ka Georgian", "de German", "el Greek", "gu Gujarati", "he Hebrew", "hi Hindi", "hu Hungarian", "is Icelandic",
            "id Indonesian", "ga Irish", "it Italian", "ja Japanese", "jv Javanese", "kn Kannada", "kk Kazakh", "km Khmer", "ko Korean", "ku Kurdish", "ky Kyrgyz", "lo Lao", "lv Latvian", "lt Lithuanian",
            "lb Luxembourgish", "mk Macedonian", "ms Malay", "ml Malayalam", "mt Maltese", "mr Marathi", "mn Mongolian", "ne Nepali", "no Norwegian", "nn Norwegian Nynorsk", "fa Persian", "pl Polish",
            "pt Portuguese", "pa Punjabi", "ro Romanian", "ru Russian", "sr Serbian", "si Sinhala", "sk Slovak", "sl Slovenian", "so Somali", "es Spanish", "sw Swahili", "sv Swedish", "ta Tamil",
            "te Telugu", "th Thai", "tr Turkish", "uk Ukrainian", "ur Urdu", "uz Uzbek", "vi Vietnamese", "cy Welsh", "yi Yiddish", "zu Zulu"
        };

        public static string NameOf(string code)
        {
            string l = Languages.FirstOrDefault(x => x.StartsWith(code + " ", StringComparison.Ordinal));
            return l == null ? code : l.Substring(code.Length + 1);
        }

        private const string Notes = "\u2669\u266A\u266B\u266C";
        private const string Uncased = "ja zh zh_Hant th lo km my";

        /// <summary>One subtitle, without the things around its words: dashes, music notes and brackets come back later.</summary>
        private class Part
        {
            public SubLine Line;
            public RichLine Rich;
            public string Before, After, Text;
            /// <summary>The look of every letter of the text.</summary>
            public List<RunFmt> Looks = new List<RunFmt>();
            public bool TwoRows;
            /// <summary>Where the text starts in the joined text of its unit.</summary>
            public int At;
        }

        /// <summary>Some of the text, in the joined text and in the list of things to translate.</summary>
        private class Piece
        {
            public int At, Length, Request;
            public RunFmt Look;
        }

        private class Unit
        {
            public List<Part> Parts = new List<Part>();
            public string Text;
            public List<Piece> Sentences = new List<Piece>(), Phrases = new List<Piece>();
        }

        private readonly List<Unit> _units = new List<Unit>();
        private readonly Dictionary<string, int> _known = new Dictionary<string, int>();

        /// <summary>Everything that has to be translated, each text once.</summary>
        public readonly List<string> Requests = new List<string>();
        /// <summary>How many lines have codes that can't be rewritten and stay as they are.</summary>
        public int Skipped { get; private set; }
        public int Count { get { return _units.Sum(u => u.Parts.Count); } }

        // ---------------------------------------------------------------- Before

        public Translation(IEnumerable<SubLine> lines)
        {
            List<Part> parts = new List<Part>();
            foreach (SubLine l in lines.Where(x => !x.IsComment).OrderBy(x => x.Start))
            {
                RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                if (!r.Plain.Any(char.IsLetter)) continue;
                if (r.Advanced) { Skipped++; continue; }
                parts.Add(MakePart(l, r));
            }
            // Lines are only joined when the text has full stops and question marks, because otherwise nobody can tell where a sentence ends.
            bool marked = parts.Count(p => Ends(p.Text)) >= parts.Count * 0.25;
            List<Unit> open = new List<Unit>();
            foreach (Part p in parts)
            {
                Unit u = !marked || p.Before.Length > 0 ? null : open.LastOrDefault(x => Continues(x, p));
                if (u == null)
                {
                    _units.Add(u = new Unit());
                    open.Add(u);
                    if (open.Count > 6) open.RemoveAt(0);
                }
                u.Parts.Add(p);
            }
            foreach (Unit u in _units) Prepare(u);
        }

        private static bool Ends(string s) { return Regex.IsMatch(s, "[\\.\\?!\u2026\u3002\uFF1F\uFF01][\"'\u201D\u2019\\)\\]\u300D\u300F]*$"); }

        /// <summary>The next line goes on with the sentence of this one when the same person says it right after.</summary>
        private static bool Continues(Unit u, Part next)
        {
            Part last = u.Parts[u.Parts.Count - 1];
            long gap = next.Line.Start - last.Line.End;
            // A capital letter after a pause starts something new, even when the full stop is missing.
            if (gap > 600 && char.IsUpper(next.Text[0]) && !Regex.IsMatch(next.Text, @"^I\b")) return false;
            return last.Line.Style == next.Line.Style && gap > -300 && gap < 2500 && last.After.Length == 0 && !Ends(last.Text)
                && u.Parts.Count < 8 && u.Parts.Sum(p => p.Text.Length) + next.Text.Length < 260;
        }

        private static Part MakePart(SubLine l, RichLine r)
        {
            string s = r.Plain;
            int a = Regex.Match(s, "^[\\s" + Notes + "]*(?:[-\u2013\u2014]\\s*(?=\\S))?[\\s" + Notes + "]*").Length, b = s.Length - Regex.Match(s, "[\\s" + Notes + "]*$").Length;
            // A sound like [door closes] is translated inside its brackets.
            if (b - a > 2 && (s[a] == '[' && s[b - 1] == ']' || s[a] == '(' && s[b - 1] == ')')) { a++; b--; }
            Part p = new Part { Line = l, Rich = r, Before = s.Substring(0, a), After = s.Substring(b), TwoRows = s.Substring(a, b - a).Trim().Contains("\n") };
            List<RunFmt> looks = r.Runs.SelectMany(run => Enumerable.Repeat(run, run.T.Length)).ToList();
            StringBuilder text = new StringBuilder();
            for (int i = a; i < b; i++)
            {
                bool space = char.IsWhiteSpace(s[i]);
                if (space && (text.Length == 0 || text[text.Length - 1] == ' ')) continue;
                text.Append(space ? ' ' : s[i]);
                p.Looks.Add(looks[i]);
            }
            while (text.Length > 0 && text[text.Length - 1] == ' ') { text.Length--; p.Looks.RemoveAt(p.Looks.Count - 1); }
            p.Text = text.ToString();
            return p;
        }

        private static bool IsCjk(char c) { return c >= '\u3040' && c <= '\u30FF' || c >= '\u3400' && c <= '\u9FFF'; }

        private int Ask(string text)
        {
            int n;
            if (_known.TryGetValue(text, out n)) return n;
            Requests.Add(text);
            return _known[text] = Requests.Count - 1;
        }

        private static readonly Regex SentenceEnd = new Regex("(?<=[\\.\\?!\u2026][\"'\u201D\u2019\\)\\]]*)\\s+(?=\\S)|(?<=[\u3002\uFF1F\uFF01][\u300D\u300F]*)(?=[^\\s\u300D\u300F])");
        private static readonly Regex Short = new Regex(@"(?:^|\s)(?:Mr|Mrs|Ms|Dr|St|Prof|vs|etc|No|Jr|Sr|e\.g|i\.e|[A-Z])\.$");

        /// <summary>A text cut into its sentences.</summary>
        internal static List<string> Sentences(string text)
        {
            List<string> all = new List<string>();
            int from = 0;
            foreach (Match m in SentenceEnd.Matches(text))
            {
                if (char.IsLower(text[m.Index + m.Length]) || Short.IsMatch(text.Substring(from, m.Index - from))) continue;
                all.Add(text.Substring(from, m.Index - from).Trim());
                from = m.Index + m.Length;
            }
            all.Add(text.Substring(from).Trim());
            return all.Where(s => s.Length > 0).ToList();
        }

        private void Prepare(Unit u)
        {
            StringBuilder all = new StringBuilder();
            foreach (Part p in u.Parts)
            {
                if (all.Length > 0 && !(IsCjk(all[all.Length - 1]) && IsCjk(p.Text[0]))) all.Append(' ');
                p.At = all.Length;
                all.Append(p.Text);
            }
            u.Text = all.ToString();
            int from = 0;
            foreach (Match m in SentenceEnd.Matches(u.Text).Cast<Match>().Concat(new Match[] { null }))
            {
                int to = m == null ? u.Text.Length : m.Index, next = m == null ? to : m.Index + m.Length;
                if (m != null && (char.IsLower(u.Text[next]) || Short.IsMatch(u.Text.Substring(from, to - from)))) continue;
                if (to > from) u.Sentences.Add(new Piece { At = from, Length = to - from, Request = Ask(u.Text.Substring(from, to - from)) });
                from = next;
            }
            // Words with a color of their own are also translated alone, to find them again in the translated sentence.
            foreach (Part p in u.Parts)
            {
                if (PerLetter(p)) continue;
                RunFmt normal = MainLook(p);
                foreach (Piece s in Stretches(p).Where(x => !x.Look.SameLook(normal)))
                {
                    string words = p.Text.Substring(s.At, s.Length).Trim();
                    if (!words.Any(char.IsLetterOrDigit)) continue;
                    s.At += p.At;
                    s.Request = Ask(words.Trim(',', '.', '!', '?', ';', ':', ' '));
                    u.Phrases.Add(s);
                }
            }
        }

        /// <summary>The parts of a line that look the same. Spaces belong to what is before them.</summary>
        private static List<Piece> Stretches(Part p)
        {
            List<Piece> list = new List<Piece>();
            for (int i = 0; i < p.Text.Length; i++)
            {
                Piece last = list.Count > 0 ? list[list.Count - 1] : null;
                if (last != null && (p.Text[i] == ' ' || p.Looks[i].SameLook(last.Look))) last.Length++;
                else list.Add(new Piece { At = i, Length = 1, Look = p.Looks[i] });
            }
            return list;
        }

        /// <summary>True for a rainbow or a gradient, where the letters have colors and not the words.</summary>
        private static bool PerLetter(Part p)
        {
            int n = Stretches(p).Count;
            return n >= 4 && p.Text.Count(c => c != ' ') < 2.5 * n;
        }

        private static RunFmt MainLook(Part p)
        {
            List<KeyValuePair<RunFmt, int>> sums = new List<KeyValuePair<RunFmt, int>>();
            foreach (Piece s in Stretches(p))
            {
                int i = sums.FindIndex(x => x.Key.SameLook(s.Look));
                if (i < 0) sums.Add(new KeyValuePair<RunFmt, int>(s.Look, s.Length));
                else sums[i] = new KeyValuePair<RunFmt, int>(sums[i].Key, sums[i].Value + s.Length);
            }
            return sums.OrderByDescending(x => x.Value).First().Key;
        }

        // ---------------------------------------------------------------- After

        // The translator learned from many old subtitle files that were saved with the wrong alphabet, and repeats that in these languages.
        // The wrong letters don't exist in them, so they can always be put right.
        private static readonly Dictionary<string, string[]> Repairs = new Dictionary<string, string[]>
        {
            { "is", new[] { "\u0111\u0110\u016B\u016A\u0137\u0136\u0169\u0168", "\u00F0\u00D0\u00FE\u00DE\u00F3\u00D3\u00FD\u00DD" } },
            { "fo", new[] { "\u0111\u0110\u0137\u0136\u0169\u0168", "\u00F0\u00D0\u00F3\u00D3\u00FD\u00DD" } }
        };

        /// <summary>Takes out what the translator adds by itself, and puts back what it forgets.</summary>
        public static string Tidy(string source, string text, string language)
        {
            string s = Regex.Replace(Util.SafeText(text ?? ""), @"\s+", " ").Trim(), end = Regex.Match(source, "[\\.\\?!\u2026\u3002\uFF1F\uFF01]+[\"'\u201D\u2019\\)\\]]*$").Value;
            string[] wrong;
            if (Repairs.TryGetValue(language, out wrong)) s = string.Concat(s.Select(c => { int i = wrong[0].IndexOf(c); return i < 0 ? c : wrong[1][i]; }));
            if (!Regex.IsMatch(source, "^[-\u2013\u2014]")) s = Regex.Replace(s, "^[-\u2013\u2014]+\\s*", "");
            if (!source.Any(c => Notes.IndexOf(c) >= 0)) s = s.Trim((Notes + " ").ToCharArray());
            if (!s.Any(char.IsLetterOrDigit)) return source;
            if (end.Length == 0) s = Regex.Replace(s, "(?<![\\.])[\\.\u3002]$", "");
            else if (char.IsLetterOrDigit(s[s.Length - 1]) && !Uncased.Split(' ').Contains(language)) s += end.Replace('\u3002', '.').Replace('\uFF1F', '?').Replace('\uFF01', '!');
            if (source.Count(char.IsLetter) >= 3 && source.Where(char.IsLetter).All(char.IsUpper)) s = Upper(s, language);
            return s;
        }

        private static string Upper(string s, string language)
        {
            try { return s.ToUpper(CultureInfo.GetCultureInfo(language.Substring(0, 2))); }
            catch (CultureNotFoundException) { return s.ToUpperInvariant(); }
        }

        /// <summary>Writes the translations into the lines. "answers" belongs to Requests.</summary>
        public void Apply(IList<string> answers, string language)
        {
            foreach (Unit u in _units)
            {
                // The whole translated text, and where each of its sentences came from.
                StringBuilder all = new StringBuilder();
                List<Piece> now = new List<Piece>();
                foreach (Piece s in u.Sentences)
                {
                    string t = Tidy(Requests[s.Request], answers[s.Request], language);
                    if (all.Length > 0 && !(IsCjk(t[0]) && Uncased.Contains(language))) all.Append(' ');
                    now.Add(new Piece { At = all.Length, Length = t.Length });
                    all.Append(t);
                }
                string text = all.ToString();
                List<Match> words = RichLine.WordMatches(text);
                Func<double, double> cameFrom = at =>
                {
                    int i = now.FindLastIndex(s => s.At <= at);
                    if (i < 0) return 0;
                    return u.Sentences[i].At + Math.Min(1, (at - now[i].At) / Math.Max(1, now[i].Length)) * u.Sentences[i].Length;
                };
                RunFmt[] special = new RunFmt[text.Length];
                foreach (Piece p in u.Phrases)
                {
                    int a, b;
                    if (!FindWords(words, Tidy(Requests[p.Request], answers[p.Request], language), p, u.Text, cameFrom, out a, out b)) continue;
                    int first = words[a].Index, last = words[b].Index + words[b].Length;
                    // A comma or full stop after the words keeps its normal color, unless it had the color too.
                    char tail = u.Text[Math.Min(u.Text.Length, p.At + p.Length) - 1];
                    if (char.IsLetterOrDigit(tail) || tail == ' ') while (last > first + 1 && char.IsPunctuation(text[last - 1])) last--;
                    for (int i = first; i < last; i++) special[i] = p.Look;
                }

                int from = 0;
                List<int> cuts = Cut(u, text, words, cameFrom);
                for (int i = 0; i < u.Parts.Count; i++)
                {
                    int to = cuts == null || i == u.Parts.Count - 1 ? text.Length : words[cuts[i]].Index;
                    if (cuts == null) from = 0;
                    Write(u.Parts[i], text.Substring(from, to - from), special.Skip(from).Take(to - from).ToList(), language);
                    from = to;
                }
            }
        }

        /// <summary>
        /// Deals the words of a translated sentence out over its lines, so every line says about the same as before.
        /// Returns the first word of every next line, or null when there are fewer words than lines: then each line shows all of them.
        /// </summary>
        private static List<int> Cut(Unit u, string text, List<Match> words, Func<double, double> cameFrom)
        {
            int lines = u.Parts.Count, at = 0;
            if (words.Count < lines) return null;
            List<int> cuts = new List<int>();
            for (int i = 1; i < lines; i++)
            {
                int best = at + 1;
                double least = double.MaxValue;
                for (int w = at + 1; w <= words.Count - (lines - i); w++)
                {
                    double off = Math.Abs(cameFrom(words[w].Index) - u.Parts[i].At);
                    char before = words[w - 1].Value[words[w - 1].Length - 1];
                    if (".?!\u2026\u3002\uFF1F\uFF01".IndexOf(before) >= 0) off -= 8;
                    else if (",;:\u3001\uFF0C".IndexOf(before) >= 0) off -= 5;
                    if (off < least) { least = off; best = w; }
                }
                cuts.Add(best);
                at = best;
            }
            return cuts;
        }

        private static string Bare(string s) { return new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()); }

        /// <summary>True when two words are probably forms of the same word, like "car" and "cars".</summary>
        private static bool Alike(string a, string b)
        {
            if (a.Length == 0 || b.Length == 0) return false;
            if (a == b) return true;
            int same = 0, shorter = Math.Min(a.Length, b.Length);
            while (same < shorter && a[same] == b[same]) same++;
            return same >= 3 && same >= shorter * 0.6;
        }

        /// <summary>Finds the words that had a color of their own in the translated sentence. When they aren't there, the words at the same place are taken.</summary>
        private static bool FindWords(List<Match> words, string phrase, Piece source, string sourceText, Func<double, double> cameFrom, out int first, out int last)
        {
            first = last = 0;
            if (words.Count == 0) return false;
            List<string> wanted = RichLine.WordMatches(phrase).Select(m => Bare(m.Value)).Where(x => x.Length > 0).ToList(), have = words.Select(m => Bare(m.Value)).ToList();
            double middle = source.At + source.Length / 2.0, best = 0;
            for (int a = 0; a < have.Count; a++)
            {
                if (!wanted.Any(x => Alike(x, have[a]))) continue;
                for (int b = a; b < Math.Min(have.Count, a + wanted.Count + 1); b++)
                {
                    if (!wanted.Any(x => Alike(x, have[b]))) continue;
                    int hits = wanted.Count(x => have.Skip(a).Take(b - a + 1).Any(y => Alike(x, y)));
                    double away = Math.Abs(cameFrom((words[a].Index + words[b].Index + words[b].Length) / 2.0) - middle) / Math.Max(1, sourceText.Length);
                    double score = hits / (double)wanted.Count - (b - a + 1 - hits) * 0.2 - away * 0.3;
                    if (score > best) { best = score; first = a; last = b; }
                }
            }
            if (best >= 0.3) return true;
            List<Match> old = RichLine.WordMatches(sourceText);
            int count = Math.Max(1, (int)Math.Round(old.Count(m => m.Index >= source.At && m.Index < source.At + source.Length) * words.Count / (double)Math.Max(1, old.Count)));
            int near = Enumerable.Range(0, words.Count).OrderBy(i => Math.Abs(cameFrom(words[i].Index + words[i].Length / 2.0) - middle)).First();
            first = Math.Max(0, Math.Min(words.Count - count, near - (count - 1) / 2));
            last = Math.Min(words.Count - 1, first + count - 1);
            return true;
        }

        private static void Write(Part p, string text, List<RunFmt> special, string language)
        {
            int cut = text.Length - text.TrimStart().Length;
            special = special.Skip(cut).ToList();
            text = text.Trim();
            if (text.Length == 0) return;
            string was = p.Rich.Plain;
            char[] letters = text.ToCharArray();
            if (p.TwoRows && text.Length > 16)
            {
                // Two rows of about the same length again.
                int middle = Enumerable.Range(0, text.Length).Where(i => text[i] == ' ').DefaultIfEmpty(-1).OrderBy(i => Math.Abs(i - text.Length / 2)).First();
                if (middle > 0) letters[middle] = '\n';
            }
            RunFmt normal = MainLook(p);
            List<RunFmt> runs = new List<RunFmt> { p.Looks[0].With(p.Before) };
            if (PerLetter(p))
            {
                List<RunFmt> old = p.Looks.Where((l, i) => p.Text[i] != ' ').ToList();
                int total = text.Count(c => !char.IsWhiteSpace(c)), n = 0;
                for (int i = 0; i < letters.Length; i++)
                {
                    if (char.IsWhiteSpace(letters[i])) { runs.Add(runs[runs.Count - 1].With(letters[i].ToString())); continue; }
                    double at = total < 2 ? 0 : n++ / (double)(total - 1) * (old.Count - 1);
                    RunFmt a = old[(int)at], b = old[Math.Min(old.Count - 1, (int)at + 1)], run = a.With(letters[i].ToString());
                    if (a.Text != null && b.Text != null) run.Text = Presets.BlendAt(new[] { a.Text.Value, b.Text.Value }, at - (int)at);
                    runs.Add(run);
                }
            }
            else for (int i = 0; i < letters.Length; i++) runs.Add((special[i] ?? normal).With(letters[i].ToString()));
            runs.Add(p.Looks[p.Looks.Count - 1].With(p.After));
            p.Rich.Runs = runs;
            p.Rich.Merge();
            p.Rich.Retime(was, p.Line.Duration);
            p.Line.Text = p.Rich.ToAss(p.Line.StyleObject, p.Line.Duration);
        }
    }

    /// <summary>
    /// The translator itself: MADLAD-400 3B by Google (Apache 2.0), in the small form that Nextcloud made of it.
    /// It runs on this PC with the same engine as WhisperX, so no text is sent anywhere.
    /// </summary>
    public static class Translator
    {
        private class ModelFile
        {
            public string Name, Sha256;
            public long Bytes;
        }

        public static readonly string Folder = Path.Combine(SpeechTools.Models, "translate-madlad400-3b");
        private const string Url = "https://huggingface.co/Nextcloud-AI/madlad400-3b-mt-ct2-int8_float32/resolve/b8da9b9ff845763271d2d494128daf27de122ed3/";
        private static readonly ModelFile[] Files =
        {
            new ModelFile { Name = "config.json", Bytes = 224, Sha256 = "90fb54962455a4e0a0bc7235c0f063d7e46d9c1a1ae003af8059809abd6aeece" },
            new ModelFile { Name = "shared_vocabulary.json", Bytes = 5477099, Sha256 = "c327551ce3ca6efc7b437e11a267f79979893332dda8a1d146e2c950815193f8" },
            new ModelFile { Name = "tokenizer.json", Bytes = 16629031, Sha256 = "a2799ccc696b752ba00c34f58726bfe253a04921ceb6cfc620400f560474790b" },
            new ModelFile { Name = "model.bin", Bytes = 2950208329, Sha256 = "77b9fd9ab97c1259d07089b5f854393dad81bc5fb5647d3f9a5d101c94f40daa" }
        };

        private static bool IsHere(ModelFile f)
        {
            FileInfo i = new FileInfo(Path.Combine(Folder, f.Name));
            return i.Exists && i.Length == f.Bytes;
        }

        public static bool HasModel { get { return Files.All(IsHere); } }

        /// <summary>What still has to be downloaded.</summary>
        public static List<string> Missing()
        {
            List<string> list = new List<string>();
            if (!HasModel) list.Add("the translator (" + SpeechTools.Size(Files.Where(f => !IsHere(f)).Sum(f => f.Bytes)) + ")");
            if (!SpeechTools.HasWhisperX && !File.Exists(SpeechTools.Python)) list.Add(NewPc.Name);
            return list;
        }

        public static void GetFiles(Action<string, string, long, string, string> download)
        {
            foreach (ModelFile f in Files)
                if (!IsHere(f)) download(Url + f.Name, Path.Combine(Folder, f.Name), f.Bytes, f.Sha256, "Downloading the translator");
        }
    }

    public partial class SpeechJob
    {
        /// <summary>
        /// Translates texts into many languages. "got" is called on this thread as soon as one language is done, so what is finished stays
        /// finished when somebody stops it. Returns how many languages were done.
        /// </summary>
        public int TranslateAll(List<string> texts, List<string> languages, Action<string, List<string>> got)
        {
            return InWork(() =>
            {
                EnsureWhisperX();
                Translator.GetFiles(Download);
                string job = Path.Combine(_work, "translate.json"), answer = Path.Combine(_work, "translate-result.json"), error = null;
                File.WriteAllText(job, _json.Serialize(new Dictionary<string, object> { { "texts", texts }, { "all", languages }, { "folder", Translator.Folder }, { "out", answer } }), new UTF8Encoding(false));
                Say(1, "Starting the translator");
                int done = 0;
                Exception bad = null;
                int code = Start(SpeechTools.Python, "-I -X utf8 " + Quote(HelperFile()) + " translate " + Quote(job), l =>
                {
                    Match m = Regex.Match(l, @"^@@(-?\d+) (.*)$");
                    if (m.Success) Say(Util.ParseInt(m.Groups[1].Value, -1), m.Groups[2].Value);
                    else if (l.StartsWith("@@! ")) error = l.Substring(4);
                    else if (l.StartsWith("@@= ") && bad == null)
                    {
                        string language = l.Substring(4).Trim();
                        try
                        {
                            Dictionary<string, object> result = (Dictionary<string, object>)_json.DeserializeObject(File.ReadAllText(answer + "." + language, Encoding.UTF8));
                            List<string> found = ((IEnumerable)result["texts"]).Cast<string>().ToList();
                            if (found.Count != texts.Count) throw new SpeechException("The translator lost some of the text.");
                            got(language, found);
                            done++;
                        }
                        // For example a full disk. The rest would not work either.
                        catch (Exception ex) { bad = ex; Kill(_process); }
                    }
                }, null);
                if (bad != null) throw new SpeechException("The files couldn't be written. " + bad.Message);
                Stop();
                if (code != 0) throw new SpeechException("The translator stopped. " + (error ?? "Code " + code));
                return done;
            });
        }

        /// <summary>Translates texts on this PC. The answers have the same order. Blocks, so it belongs on a background thread.</summary>
        public List<string> Translate(List<string> texts, string language)
        {
            return InWork(() =>
            {
                EnsureWhisperX();
                Translator.GetFiles(Download);
                string job = Path.Combine(_work, "translate.json"), answer = Path.Combine(_work, "translate-result.json"), error = null;
                File.WriteAllText(job, _json.Serialize(new Dictionary<string, object> { { "texts", texts }, { "to", language }, { "folder", Translator.Folder }, { "out", answer } }), new UTF8Encoding(false));
                Say(1, "Starting the translator");
                int code = Start(SpeechTools.Python, "-I -X utf8 " + Quote(HelperFile()) + " translate " + Quote(job), l =>
                {
                    Match m = Regex.Match(l, @"^@@(-?\d+) (.*)$");
                    if (m.Success) Say(Util.ParseInt(m.Groups[1].Value, -1), m.Groups[2].Value);
                    else if (l.StartsWith("@@! ")) error = l.Substring(4);
                }, null);
                Stop();
                if (code != 0 || !File.Exists(answer)) throw new SpeechException("The translator stopped. " + (error ?? "Code " + code));
                Dictionary<string, object> result = (Dictionary<string, object>)_json.DeserializeObject(File.ReadAllText(answer, Encoding.UTF8));
                List<string> found = ((IEnumerable)result["texts"]).Cast<string>().ToList();
                if (found.Count != texts.Count) throw new SpeechException("The translator lost some of the text.");
                return found;
            });
        }
    }
}
