using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace YTColorSubtitles
{
    /// <summary>The words around a video on YouTube: its title and its description.</summary>
    public class VideoPage
    {
        /// <summary>YouTube takes no more letters than this.</summary>
        public const int TitleMax = 100, AboutMax = 5000;
        private const string Key = "Video Page";

        public string Title = "", About = "";

        public bool IsEmpty { get { return Title.Trim().Length == 0; } }

        /// <summary>The file with the subtitles remembers them. Other programs leave that line alone.</summary>
        public static VideoPage Of(SubDoc doc)
        {
            string i = doc.ExtraInfo.FirstOrDefault(x => x.StartsWith(Key + ":", StringComparison.Ordinal));
            if (i == null) return new VideoPage();
            try
            {
                Dictionary<string, string> d = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(i.Substring(Key.Length + 1).Trim());
                string t, a;
                return new VideoPage { Title = d.TryGetValue("title", out t) && t != null ? t : "", About = d.TryGetValue("about", out a) && a != null ? a : "" };
            }
            catch (ArgumentException) { return new VideoPage(); }
            catch (InvalidOperationException) { return new VideoPage(); }
        }

        /// <summary>Returns true when that is something new.</summary>
        public bool KeepIn(SubDoc doc)
        {
            VideoPage old = Of(doc);
            if (old.Title == Title && old.About == About) return false;
            doc.ExtraInfo.RemoveAll(x => x.StartsWith(Key + ":", StringComparison.Ordinal));
            if (Title.Trim().Length + About.Trim().Length > 0) doc.ExtraInfo.Add(Key + ": " + new JavaScriptSerializer().Serialize(new Dictionary<string, string> { { "title", Title }, { "about", About } }));
            return true;
        }

        /// <summary>What YouTube takes: no pointed brackets, and not too long. It is never cut in the middle of a word.</summary>
        public VideoPage Fitting()
        {
            Func<string, string> clean = s => s.Replace('<', '\u2039').Replace('>', '\u203A').Replace("\r", "").Trim();
            return new VideoPage { Title = Shorten(Regex.Replace(clean(Title), @"\s+", " "), TitleMax, ' '), About = Shorten(clean(About), AboutMax, '\n') };
        }

        private static string Shorten(string s, int most, char at)
        {
            if (s.Length <= most) return s;
            int cut = s.LastIndexOf(at, most - 1);
            if (cut < most / 2) cut = char.IsHighSurrogate(s[most - 2]) ? most - 2 : most - 1;
            return s.Substring(0, cut).TrimEnd(' ', ',', ';', ':', '-', '|', '\n') + (at == ' ' ? "\u2026" : "");
        }

        // ---------------------------------------------------------------- Lines for the description

        private static readonly Dictionary<string, string[]> Ready = new Dictionary<string, string[]>
        {
            { "en", new[] { "\U0001F3A8 Turn on subtitles to see the colors!", "Who has which color:" } },
            { "es", new[] { "\U0001F3A8 \u00A1Activa los subt\u00EDtulos para ver los colores!", "Qui\u00E9n tiene cada color:" } },
            { "de", new[] { "\U0001F3A8 Schalte die Untertitel ein, um die Farben zu sehen!", "Wer hat welche Farbe:" } },
            { "is", new[] { "\U0001F3A8 Kveiktu \u00E1 textanum til a\u00F0 sj\u00E1 litina!", "Hver er me\u00F0 hva\u00F0a lit:" } }
        };

        private static string[] In(string language) { string[] r; return Ready.TryGetValue((language ?? "en").Split('_', '-')[0], out r) ? r : Ready["en"]; }

        /// <summary>One of the ready sentences in another language, or null when a line is something else or there is none.</summary>
        internal static string ReadyIn(string line, string language)
        {
            string[] to;
            if (!Ready.TryGetValue(language, out to)) return null;
            foreach (string[] r in Ready.Values) { int i = Array.IndexOf(r, line.Trim()); if (i >= 0) return to[i]; }
            return null;
        }

        /// <summary>Many people watch without subtitles and would never see the colors. This goes to the top, where YouTube shows it without a click.</summary>
        public void AddTurnOn(string language)
        {
            List<string> lines = Rows(About).Where(l => !Ready.Values.Any(r => r[0] == l.Trim())).ToList();
            About = In(language)[0] + "\n" + (lines.Any(l => l.Trim().Length > 0) ? "\n" + string.Join("\n", lines).TrimStart('\n') : "");
        }

        /// <summary>Who has which color, with a little colored picture for everybody. An old list is replaced. Returns false when nobody has a name.</summary>
        public bool AddWho(string language, List<Speaker> people)
        {
            List<Speaker> known = people.Where(p => !MainNames.IsUnknown(p.Name)).ToList();
            if (known.Count == 0) return false;
            List<string> lines = Rows(About), dots = ColorSight.Dots(known.Select(p => p.Color));
            int head = lines.FindIndex(l => Ready.Values.Any(r => r[1] == l.Trim()));
            if (head >= 0)
            {
                int end = head + 1;
                while (end < lines.Count && lines[end].Trim().Length > 0) end++;
                lines.RemoveRange(head, end - head);
            }
            string old = string.Join("\n", lines).TrimEnd();
            About = (old.Length > 0 ? old + "\n\n" : "") + In(language)[1] + "\n" + string.Join("\n", known.Select((p, i) => dots[i] + " " + p.Name));
            return true;
        }

        internal static List<string> Rows(string s) { return s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList(); }

        /// <summary>All languages for the extension in the browser.</summary>
        public static string ForBrowser(Dictionary<string, VideoPage> all)
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(new Dictionary<string, object> { { "titles", all.Select(p => new Dictionary<string, string> { { "language", p.Key }, { "title", p.Value.Title }, { "about", p.Value.About } }).ToArray() } });
        }

        /// <summary>All languages in one file to read, for somebody who copies them by hand.</summary>
        public static string ToRead(Dictionary<string, VideoPage> all)
        {
            StringBuilder s = new StringBuilder();
            foreach (KeyValuePair<string, VideoPage> p in all) s.Append("=== ").Append(Translation.NameOf(p.Key)).Append(" ===\r\n").Append(p.Value.Title).Append("\r\n\r\n").Append(p.Value.About.Replace("\n", "\r\n")).Append("\r\n\r\n\r\n");
            return s.ToString();
        }
    }

    /// <summary>
    /// Puts a title and a description into another language. Links, hashtags, credits and the names of people stay as they are,
    /// and so do the emojis, bullets and times in front of a line.
    /// </summary>
    public class PageTranslation
    {
        /// <summary>A part of a line. Without requests it stays as it is.</summary>
        private class Part { public string Before = "", After = ""; public List<int> Requests = new List<int>(); }
        private class Row { public string Old; public List<Part> Parts = new List<Part>(); }

        /// <summary>Everything that has to be translated, each text once.</summary>
        public readonly List<string> Requests = new List<string>();
        private readonly List<Row> _title, _about;
        private readonly HashSet<string> _names;

        private static readonly Regex Fixed = new Regex(@"https?:|www\.|\b[\w-]+\.(?:com|net|org|tv|gg|io|app|be|au|is|de|es|uk)\b|\bCC[ -]BY\b|\u00A9|\bcredits?\b|\bby\s+[""'\u300C\u201C@]?\p{Lu}", RegexOptions.CultureInvariant);
        private static readonly Regex Around = new Regex(@"^(?<b>[^\p{L}\p{N}#@""'\u201C\u201E\u00BF\u00A1(\[]*(?:\d{1,2}(?::\d\d){1,2}[^\p{L}\p{N}#@""'\u201C\u201E\u00BF\u00A1(\[]*)?)(?<t>.*?)(?<a>[^\p{L}\p{N}\p{M}.?!\u2026)\]""'\u201D\u3002\uFF1F\uFF01:]*)$", RegexOptions.Singleline);
        private static readonly Regex Divider = new Regex(@"\s+[|\u2022\u00B7]\s+");

        public PageTranslation(VideoPage page, IEnumerable<string> names)
        {
            _names = new HashSet<string>(names.Where(n => n != null), StringComparer.CurrentCultureIgnoreCase);
            _title = VideoPage.Rows(page.Title).Select(Read).ToList();
            _about = VideoPage.Rows(page.About).Select(Read).ToList();
        }

        private Row Read(string line)
        {
            Row r = new Row { Old = line };
            if (!line.Any(char.IsLetter) || Fixed.IsMatch(line)) return r;
            int from = 0;
            foreach (Match m in Divider.Matches(line).Cast<Match>().Concat(new Match[] { null }))
            {
                int to = m == null ? line.Length : m.Index;
                r.Parts.Add(ReadPart(line.Substring(from, to - from), m == null ? "" : m.Value));
                if (m != null) from = m.Index + m.Length;
            }
            return r;
        }

        private Part ReadPart(string s, string divider)
        {
            Match m = Around.Match(s);
            string text = m.Groups["t"].Value;
            bool stays = !text.Any(char.IsLetter) || _names.Contains(text.Trim()) || text.Split(' ').All(w => w.Length == 0 || w[0] == '#' || w[0] == '@');
            if (stays) return new Part { Before = s, After = divider };
            Part p = new Part { Before = m.Groups["b"].Value, After = m.Groups["a"].Value + divider };
            foreach (string one in Translation.Sentences(text))
            {
                int n = Requests.IndexOf(one);
                if (n < 0) { n = Requests.Count; Requests.Add(one); }
                p.Requests.Add(n);
            }
            return p;
        }

        /// <summary>"answers" belongs to Requests.</summary>
        public VideoPage Apply(IList<string> answers, string language)
        {
            bool close = Regex.IsMatch(language, "^(?:ja|zh|zh_Hant)$");
            Func<Row, string> write = r => r.Parts.Count == 0 ? r.Old : VideoPage.ReadyIn(r.Old, language)
                ?? string.Concat(r.Parts.Select(p => p.Before + string.Join(close ? "" : " ", p.Requests.Select(n => Translation.Tidy(Requests[n], answers[n], language))) + p.After));
            return new VideoPage { Title = string.Join(" ", _title.Select(write)), About = string.Join("\n", _about.Select(write)) }.Fitting();
        }
    }
}