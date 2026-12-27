using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace YTColorSubtitles
{
    /// <summary>A word that the spell checker doesn't know.</summary>
    public class Mistake
    {
        public string Word;
        public int Count;
        public string[] Suggestions;
    }

    /// <summary>The spell checker that is built into Windows. It knows the languages that are installed in the Windows settings.</summary>
    public class Speller
    {
        [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFactory
        {
            IStrings SupportedLanguages();
            [return: MarshalAs(UnmanagedType.Bool)] bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string tag);
            IChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string tag);
        }

        [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IChecker
        {
            [return: MarshalAs(UnmanagedType.LPWStr)] string LanguageTag();
            IErrors Check([MarshalAs(UnmanagedType.LPWStr)] string text);
            IStrings Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
        }

        [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IErrors { [PreserveSig] int Next(out IError error); }

        [ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IError
        {
            uint StartIndex();
            uint Length();
            /// <summary>3 means "take it out", for a word that is there twice in a row.</summary>
            int Action();
        }

        [ComImport, Guid("00000101-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IStrings { [PreserveSig] int Next(int count, [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr, SizeParamIndex = 0)] string[] text, IntPtr fetched); }

        private static IFactory _factory;
        private static bool _tried;
        private static string[] _languages;
        private readonly IChecker _checker;
        public readonly string Tag;

        private static IFactory Factory
        {
            get
            {
                if (_tried) return _factory;
                _tried = true;
                // Windows 7 doesn't have it.
                try { _factory = (IFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"))); }
                catch (COMException) { }
                catch (InvalidCastException) { }
                return _factory;
            }
        }

        private static List<string> All(IStrings list, int most)
        {
            List<string> all = new List<string>();
            string[] one = new string[1];
            while (all.Count < most && list.Next(1, one, IntPtr.Zero) == 0) all.Add(one[0]);
            return all;
        }

        /// <summary>The languages Windows can check on this PC, like "en-US".</summary>
        public static string[] Languages { get { return _languages ?? (_languages = Factory == null ? new string[0] : All(Factory.SupportedLanguages(), 200).ToArray()); } }

        /// <summary>The best installed spell checker for a language like "en" or "en-GB", or null.</summary>
        public static string Best(string language)
        {
            if (string.IsNullOrEmpty(language)) return null;
            string exact = Languages.FirstOrDefault(l => string.Equals(l, language, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
            string two = language.Split('-', '_')[0], own = System.Globalization.CultureInfo.CurrentCulture.Name;
            if (two == "no") two = "nb";
            List<string> same = Languages.Where(l => l.Split('-')[0].Equals(two, StringComparison.OrdinalIgnoreCase)).ToList();
            // Of all kinds of English, the one of this PC.
            return same.FirstOrDefault(l => l.Equals(own, StringComparison.OrdinalIgnoreCase)) ?? same.FirstOrDefault(l => l == "en-US") ?? same.FirstOrDefault();
        }

        private Speller(string tag, IChecker checker) { Tag = tag; _checker = checker; }

        public static Speller For(string tag)
        {
            if (tag == null || Factory == null) return null;
            try { return new Speller(tag, Factory.CreateSpellChecker(tag)); }
            catch (COMException) { return null; }
            catch (ArgumentException) { return null; }
        }

        /// <summary>The words in a text that are probably wrong.</summary>
        public List<string> Check(string text)
        {
            List<string> wrong = new List<string>();
            if (!text.Any(char.IsLetter)) return wrong;
            IErrors errors = _checker.Check(text);
            IError e;
            while (errors.Next(out e) == 0 && e != null)
            {
                int at = (int)e.StartIndex(), length = (int)e.Length();
                if (at < 0 || length <= 0 || at + length > text.Length) continue;
                // Songs repeat words on purpose.
                if (e.Action() == 3) continue;
                string word = text.Substring(at, length).Trim();
                if (word.Any(char.IsLetter) && !word.Contains(" ") && !LongWords.Is(word) && !MyWords.Has(word)) wrong.Add(word);
            }
            return wrong;
        }

        public string[] Suggest(string word) { return All(_checker.Suggest(word), 6).Where(s => s != word).Take(5).ToArray(); }

        /// <summary>The words that are wrong in some lines, each one with all its places.</summary>
        public IEnumerable<IGrouping<string, string>> Wrong(IEnumerable<SubLine> lines)
        {
            return lines.Where(l => !l.IsComment).SelectMany(l => Check(RichLine.Parse(l.Text, l.StyleObject, l.Duration).Plain.Replace('\n', ' ').Replace('\u00A0', ' '))).GroupBy(w => w);
        }

        /// <summary>Everything that is wrong in some lines, the most frequent first.</summary>
        public List<Mistake> CheckAll(IEnumerable<SubLine> lines)
        {
            return Wrong(lines).OrderByDescending(g => g.Count()).Select(g => new Mistake { Word = g.Key, Count = g.Count(), Suggestions = Suggest(g.Key) }).ToList();
        }
    }

    /// <summary>Words that are right although the spell checker doesn't know them, like names.</summary>
    public static class MyWords
    {
        // The text box can read this kind of file too. Not a constant, so the tests have words of their own.
        public static string FileName = Path.Combine(SpeechTools.Root, "words.lex");
        private static HashSet<string> _all;

        private static HashSet<string> All
        {
            get
            {
                if (_all != null) return _all;
                _all = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
                try { if (File.Exists(FileName)) foreach (string l in File.ReadAllLines(FileName, Encoding.Unicode)) if (l.Trim().Length > 0 && l[0] != '#') _all.Add(l.Trim()); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return _all;
            }
        }

        public static void ReadAgain() { _all = null; }
        /// <summary>The remembered words that start with a big letter, which are names most of the time.</summary>
        public static IEnumerable<string> Names { get { return All.Where(w => char.IsUpper(w[0]) && w.Length > 2).OrderBy(w => w).ToList(); } }
        // "Blitz's" is right when "Blitz" is.
        public static bool Has(string word) { return All.Contains(word) || YTColorSubtitles.Names.Find(word) != null || All.Contains(Regex.Replace(word, "['\u2019]s$", "")); }

        public static void Add(string word)
        {
            if (!All.Add(word.Trim())) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                File.WriteAllLines(FileName, All.OrderBy(w => w), Encoding.Unicode);
            }
            // It counts until the app is closed.
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
