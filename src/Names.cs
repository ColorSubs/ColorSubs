using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace YTColorSubtitles
{
    /// <summary>A person, and the look their subtitles get.</summary>
    public class NamedLook
    {
        public string Name;
        /// <summary>The name of a color of "Color Crew" like "Crew green", or of a preset.</summary>
        public string Look;
    }

    /// <summary>The names that the app gives to people it doesn't know, like "Person 2".</summary>
    public static class MainNames
    {
        private static readonly Regex Nobody = new Regex(@"^Person \d+$");
        public static bool IsUnknown(string name) { return string.IsNullOrWhiteSpace(name) || Nobody.IsMatch(name.Trim()); }
    }

    /// <summary>
    /// Names in front of a line, like "Blitz: Hello". They say who is talking, and the subtitle gets the look of that person.
    /// The looks are the same in every file.
    /// </summary>
    public static class Names
    {
        // Not a constant, so the tests have names of their own.
        public static string FileName = Path.Combine(SpeechTools.Root, "names.json");
        private static List<NamedLook> _all;

        public static List<NamedLook> All { get { return _all ?? (_all = Read()); } }
        public static void ReadAgain() { _all = null; }

        private static List<NamedLook> Read()
        {
            try
            {
                if (!File.Exists(FileName)) return new List<NamedLook>();
                List<NamedLook> list = new JavaScriptSerializer().Deserialize<List<NamedLook>>(File.ReadAllText(FileName, Encoding.UTF8)) ?? new List<NamedLook>();
                list = list.Where(n => n != null && !string.IsNullOrWhiteSpace(n.Name) && !string.IsNullOrEmpty(n.Look)).ToList();
                foreach (NamedLook n in list) n.Look = CrewPreset.NewName(n.Look);
                return list;
            }
            catch (IOException) { return new List<NamedLook>(); }
            catch (UnauthorizedAccessException) { return new List<NamedLook>(); }
            catch (ArgumentException) { return new List<NamedLook>(); }
            catch (InvalidOperationException) { return new List<NamedLook>(); }
        }

        /// <summary>Remembers the look of a person. Without a look, the person is forgotten.</summary>
        public static void Set(string name, string look)
        {
            List<NamedLook> list = All.Where(n => !Same(n.Name, name)).ToList();
            if (!string.IsNullOrEmpty(look)) list.Add(new NamedLook { Name = name.Trim(), Look = look });
            _all = list;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                File.WriteAllText(FileName, new JavaScriptSerializer().Serialize(list), new UTF8Encoding(false));
            }
            // It still works until the app is closed.
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static bool Same(string a, string b) { return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.CurrentCultureIgnoreCase); }
        public static NamedLook Find(string name) { return string.IsNullOrWhiteSpace(name) ? null : All.FirstOrDefault(n => Same(n.Name, name)); }

        // A name has a letter in it, so times like 12:30 are none, and neither is the start of a web address.
        private static readonly Regex Front = new Regex("^\\s*(?:[-\u2013\u2014]\\s*)?(?<cut>(?<name>[\\p{L}\\p{N}][\\p{L}\\p{N} .'\u2019_&\\-]{0,23}?)\\s*[:\uFF1A](?!//)\\s*)(?=\\S)");

        /// <summary>The name a text starts with, and the part to cut out. Null when there is none.</summary>
        public static string InFront(string plain, out int at, out int length)
        {
            Match m = Front.Match(plain ?? "");
            at = length = 0;
            if (!m.Success || !m.Groups["name"].Value.Any(char.IsLetter)) return null;
            at = m.Groups["cut"].Index;
            length = m.Groups["cut"].Length;
            return m.Groups["name"].Value.Trim();
        }

        /// <summary>Who says a line: the name in front of it, or the one that was in front before.</summary>
        public static string Of(SubLine l)
        {
            int at, length;
            return InFront(Util.StripTags(l.Text), out at, out length) ?? (string.IsNullOrWhiteSpace(l.Actor) ? null : l.Actor.Trim());
        }

        /// <summary>All the names in a file with how many lines they have, most of them first.</summary>
        public static List<KeyValuePair<string, int>> In(IEnumerable<SubLine> lines)
        {
            return lines.Where(l => !l.IsComment).Select(Of).Where(n => n != null).GroupBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => new KeyValuePair<string, int>(g.GroupBy(x => x).OrderByDescending(x => x.Count()).First().Key, g.Count())).OrderByDescending(p => p.Value).ToList();
        }

        /// <summary>Every look a person can have.</summary>
        public static List<string> Looks { get { return CrewPreset.People.Select(p => p.StyleName).Concat(Presets.Mine.Select(p => p.Name)).Concat(Presets.All.Select(p => p.Name)).ToList(); } }

        /// <summary>
        /// Gives a line the look of a person. "takeOut" also takes the name out of the text, and the file remembers it.
        /// Returns false for lines with codes of their own, and when the look isn't there anymore.
        /// </summary>
        public static bool Give(SubDoc doc, SubLine l, string name, string look, bool takeOut)
        {
            RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            if (r.Advanced) return false;
            CrewPerson who = CrewPreset.People.FirstOrDefault(p => p.StyleName == look);
            Preset preset = who != null ? null : Presets.Mine.Concat(Presets.All).FirstOrDefault(p => p.Name == look);
            if (who == null && preset == null) return false;
            int at, length;
            string was = r.Plain;
            if (takeOut && InFront(was, out at, out length) != null)
            {
                foreach (RunFmt cut in r.Slice(at, at + length)) cut.T = "";
                r.Merge();
                r.Retime(was, l.Duration);
                l.Text = r.ToAss(l.StyleObject, l.Duration);
            }
            l.Actor = name;
            if (who != null) CrewPreset.Apply(doc, new[] { l }, who, CrewPreset.PersonOf(l.StyleObject) == null ? r.Karaoke : (KaraokeMode?)null);
            else Presets.Apply(doc, new[] { l }, preset);
            return true;
        }

        /// <summary>
        /// Gives all lines with a known name their look. With "goOn", lines without a name belong to the person before them.
        /// Returns how many lines changed.
        /// </summary>
        public static int GiveAll(SubDoc doc, IEnumerable<SubLine> lines, bool takeOut, bool goOn)
        {
            int done = 0;
            string last = null;
            foreach (SubLine l in lines.Where(x => !x.IsComment).OrderBy(x => x.Start).ToList())
            {
                string name = Of(l) ?? (goOn ? last : null);
                if (name == null) continue;
                last = name;
                NamedLook known = Find(name);
                if (known != null && Give(doc, l, name, known.Look, takeOut)) done++;
            }
            return done;
        }
    }
}
