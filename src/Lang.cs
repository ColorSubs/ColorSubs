using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace YTColorSubtitles
{
    /// <summary>
    /// The language of the buttons and texts. The program is written in English, and every text goes through T on its way to the screen.
    /// The translations are text files with the English line, and under it "= " and the other language. "{0}" stands for anything, "{#0}" for a number.
    /// </summary>
    public static class Lang
    {
        /// <summary>Code and own name. To add one, put a file with that code into src\lang.</summary>
        public static readonly string[][] All = { new[] { "en", "English" }, new[] { "es", "Espa\u00F1ol" }, new[] { "de", "Deutsch" }, new[] { "is", "\u00CDslenska" } };

        public static string Code { get; private set; }
        private static Dictionary<string, string> _exact = new Dictionary<string, string>();
        private static Dictionary<string, List<KeyValuePair<Regex, string>>> _patterns = new Dictionary<string, List<KeyValuePair<Regex, string>>>();
        private static readonly Dictionary<string, string> Known = new Dictionary<string, string>();
        /// <summary>For making and testing translations: gets every text that is shown, and whether it was found.</summary>
        public static Action<string, bool> Seen;

        static Lang() { Code = "en"; }

        /// <summary>The language that was chosen, or the one of Windows when the app speaks it.</summary>
        public static string Wanted
        {
            get
            {
                string own = AppSettings.Get("language", ""), windows = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                return All.Any(l => l[0] == own) ? own : All.Any(l => l[0] == windows) ? windows : "en";
            }
        }

        public static void Use(string code)
        {
            lock (Known)
            {
                Known.Clear();
                Code = All.Any(l => l[0] == code) ? code : "en";
                Read(Code == "en" ? "" : Embedded(Code));
            }
        }

        private static string Embedded(string code)
        {
            using (Stream s = typeof(Lang).Assembly.GetManifestResourceStream("lang-" + code + ".txt"))
                return s == null ? "" : new StreamReader(s, Encoding.UTF8).ReadToEnd();
        }

        /// <summary>The pairs in a translation file.</summary>
        public static List<KeyValuePair<string, string>> Pairs(string file)
        {
            List<KeyValuePair<string, string>> all = new List<KeyValuePair<string, string>>();
            string from = null;
            foreach (string raw in file.Replace("\r", "").Split('\n'))
            {
                if (raw.StartsWith("#")) continue;
                string line = raw.Replace("\\n", "\n");
                if (line.StartsWith("= ") && from != null) { all.Add(new KeyValuePair<string, string>(from, line.Substring(2))); from = null; }
                else if (line.Trim().Length > 0) from = line;
            }
            return all;
        }

        public static void Read(string file)
        {
            _exact = new Dictionary<string, string>();
            _patterns = new Dictionary<string, List<KeyValuePair<Regex, string>>>();
            foreach (KeyValuePair<string, string> p in Pairs(file))
            {
                if (!Regex.IsMatch(p.Key, @"\{#?\d\}")) { _exact[p.Key] = p.Value; continue; }
                string r = "^" + Regex.Replace(Regex.Escape(p.Key).Replace("\\{", "{").Replace("}", "}"), @"\{(\\#|#)?(\d)\}", m => m.Groups[1].Success ? "(?<n" + m.Groups[2].Value + @">\d[\d., ]*)" : "(?<n" + m.Groups[2].Value + ">.+?)") + "$";
                string first = FirstWord(p.Key);
                List<KeyValuePair<Regex, string>> list;
                if (!_patterns.TryGetValue(first, out list)) _patterns[first] = list = new List<KeyValuePair<Regex, string>>();
                list.Add(new KeyValuePair<Regex, string>(new Regex(r, RegexOptions.Singleline | RegexOptions.CultureInvariant), p.Value));
            }
            // The one with the most fixed letters is the best fit.
            foreach (List<KeyValuePair<Regex, string>> l in _patterns.Values) l.Sort((a, b) => b.Key.ToString().Length.CompareTo(a.Key.ToString().Length));
        }

        /// <summary>The word a text starts with, or empty when it starts with something that changes.</summary>
        private static string FirstWord(string text)
        {
            Match m = Regex.Match(text, @"^[\p{L}']+(?![^\s.,:!?]*\{)");
            return m.Success ? m.Value : "";
        }

        /// <summary>A text in the language of the app. One that nobody translated stays English.</summary>
        public static string T(string text)
        {
            if (text == null || text.Length < 2 || (Code == "en" && Seen == null)) return text;
            string result;
            lock (Known)
            {
                if (Known.TryGetValue(text, out result)) return result;
                if (!text.Any(char.IsLetter)) return text;
                bool found;
                result = Whole(text, out found);
                if (Seen != null) Seen(text, found);
                if (Known.Count > 4000) Known.Clear();
                Known[text] = result;
            }
            return result;
        }

        private static string Whole(string text, out bool found)
        {
            // Icons and spaces around it.
            Match m = Regex.Match(text, @"^([^\p{L}\p{N}\[\(""'{+-]*)(.*?)(\s*)$", RegexOptions.Singleline);
            string core = m.Groups[2].Value, one = One(core);
            found = true;
            if (one != null) return m.Groups[1].Value + one + m.Groups[3].Value;
            // Sentence after sentence.
            string[] parts = Regex.Split(core, @"(\n+|(?<=[.?!][""')]?) +(?=[\p{Lu}\p{N}""'(\[]))");
            if (parts.Length > 1)
                for (int i = 0; i < parts.Length; i++)
                {
                    if (!parts[i].Any(char.IsLetter)) continue;
                    one = One(parts[i]);
                    if (one == null) found = false; else parts[i] = one;
                }
            else found = false;
            return m.Groups[1].Value + string.Concat(parts) + m.Groups[3].Value;
        }

        private static string One(string text)
        {
            string result;
            if (_exact.TryGetValue(text, out result)) return result;
            foreach (string first in new[] { FirstWord(text), "" })
            {
                List<KeyValuePair<Regex, string>> list;
                if (!_patterns.TryGetValue(first, out list)) continue;
                foreach (KeyValuePair<Regex, string> p in list)
                {
                    Match m = p.Key.Match(text);
                    if (m.Success) return Regex.Replace(p.Value, @"\{#?(\d)\}", x => m.Groups["n" + x.Groups[1].Value].Value);
                }
            }
            return null;
        }

        /// <summary>Tooltips are plain texts on all kinds of things, so they are translated when they open.</summary>
        internal static void WatchToolTips()
        {
            EventManager.RegisterClassHandler(typeof(FrameworkElement), ToolTipService.ToolTipOpeningEvent, new ToolTipEventHandler((o, e) =>
            {
                FrameworkElement el = o as FrameworkElement;
                string tip = el == null ? null : el.ToolTip as string;
                if (tip != null && T(tip) != tip) el.ToolTip = T(tip);
            }));
        }
    }

    /// <summary>
    /// The text block of this app. It has the same name as the one of Windows, so all code here uses it without knowing, and it shows its text in the
    /// language of the app. For the words of the user, like subtitles, use Own.
    /// </summary>
    public class TextBlock : System.Windows.Controls.TextBlock
    {
        static TextBlock()
        {
            TextProperty.OverrideMetadata(typeof(TextBlock), new FrameworkPropertyMetadata(string.Empty, null, (d, v) => v == null ? "" : ((TextBlock)d).Own ? v : Lang.T((string)v)));
        }

        public TextBlock() { }
        public TextBlock(System.Windows.Documents.Inline inline) : base(inline) { }

        /// <summary>True for a text of the user, which stays the way it is. Has to be set before the text.</summary>
        public bool Own { get; set; }
    }
}
