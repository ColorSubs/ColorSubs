using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace YTColorSubtitles
{
    /// <summary>Somebody who was heard in a video: how the voice sounds, and where it can be heard best.</summary>
    public class HeardPerson
    {
        /// <summary>The name when the voice is known from before, or null.</summary>
        public string Name;
        /// <summary>The fingerprint of the voice: 256 small numbers as base64.</summary>
        public string Voice;
        public double Seconds;
        /// <summary>Good places to listen to this person, as start and end in ms.</summary>
        public List<long[]> Best = new List<long[]>();

        /// <summary>For the subtitle file: the fingerprint and then the places, like "AbCd= 1200-3400 9000-12000".</summary>
        public override string ToString() { return Voice + string.Concat(Best.Select(b => " " + b[0].ToString(Util.Inv) + "-" + b[1].ToString(Util.Inv))); }

        public static HeardPerson Parse(string s)
        {
            string[] p = (s ?? "").Trim().Split(' ');
            if (!Voices.IsPrint(p[0])) return null;
            HeardPerson h = new HeardPerson { Voice = p[0] };
            foreach (Match m in p.Skip(1).Select(x => Regex.Match(x, @"^(\d{1,9})-(\d{1,9})$")).Where(m => m.Success))
                h.Best.Add(new[] { long.Parse(m.Groups[1].Value, Util.Inv), long.Parse(m.Groups[2].Value, Util.Inv) });
            return h;
        }
    }

    /// <summary>
    /// Remembers how people sound, so the app knows them again in the next video. Only numbers about the voice are kept, no sound,
    /// and they stay on this PC. One person can have several: a voice is a bit different in every video.
    /// </summary>
    public static class Voices
    {
        // Not a constant, so the tests have voices of their own.
        public static string FileName = Path.Combine(SpeechTools.Root, "voices.json");
        private const int Keep = 8;
        private static List<Known> _all;

        private class Known
        {
            public string Name;
            /// <summary>The fingerprint, the video it is from and how many seconds that person talked there.</summary>
            public List<Print> Prints = new List<Print>();
        }

        private class Print { public string Voice, From; public double Seconds; }

        public static bool IsPrint(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length != 344) return false;
            try { return Convert.FromBase64String(s).Length == 256; }
            catch (FormatException) { return false; }
        }

        private static List<Known> All
        {
            get
            {
                if (_all != null) return _all;
                _all = new List<Known>();
                try
                {
                    if (!File.Exists(FileName)) return _all;
                    object[] list = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(FileName, Encoding.UTF8)) as object[];
                    foreach (Dictionary<string, object> d in (list ?? new object[0]).OfType<Dictionary<string, object>>())
                    {
                        Known k = new Known { Name = d["name"] as string };
                        foreach (Dictionary<string, object> p in ((IEnumerable)d["voices"]).OfType<Dictionary<string, object>>())
                            if (IsPrint(p["voice"] as string)) k.Prints.Add(new Print { Voice = (string)p["voice"], From = p["from"] as string ?? "", Seconds = Convert.ToDouble(p["seconds"], Util.Inv) });
                        if (!string.IsNullOrWhiteSpace(k.Name) && k.Prints.Count > 0) _all.Add(k);
                    }
                }
                // Without the file nobody is known yet.
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                catch (KeyNotFoundException) { }
                catch (InvalidCastException) { }
                catch (FormatException) { }
                return _all;
            }
        }

        public static void ReadAgain() { _all = null; }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                File.WriteAllText(FileName, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(All.Select(k => new Dictionary<string, object>
                {
                    { "name", k.Name }, { "voices", k.Prints.Select(p => new Dictionary<string, object> { { "voice", p.Voice }, { "from", p.From }, { "seconds", Math.Round(p.Seconds, 1) } }).ToList() }
                }).ToList()), new UTF8Encoding(false));
            }
            // They count until the app is closed.
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static Known Find(string name) { return All.FirstOrDefault(k => Names.Same(k.Name, name)); }
        public static bool Knows(string name) { return Find(name) != null; }
        public static int Count { get { return All.Count; } }
        /// <summary>In how many videos the app has heard this person.</summary>
        public static int VideosOf(string name) { Known k = Find(name); return k == null ? 0 : k.Prints.Count; }

        /// <summary>Remembers a voice. The same video only counts once for each person, and belongs to one person only.</summary>
        public static void Learn(string name, string voice, string from, double seconds)
        {
            if (string.IsNullOrWhiteSpace(name) || !IsPrint(voice)) return;
            from = from ?? "";
            // Somebody else had this voice before, so that name was a mistake.
            foreach (Known other in All.Where(k => !Names.Same(k.Name, name)).ToList())
            {
                other.Prints.RemoveAll(p => p.Voice == voice);
                if (other.Prints.Count == 0) All.Remove(other);
            }
            Known mine = Find(name);
            if (mine == null) All.Add(mine = new Known { Name = name.Trim() });
            mine.Prints.RemoveAll(p => p.Voice == voice || (from.Length > 0 && string.Equals(p.From, from, StringComparison.OrdinalIgnoreCase) && p.Seconds <= seconds));
            mine.Prints.Add(new Print { Voice = voice, From = from, Seconds = seconds });
            // The longest ones tell the most about a voice, but the newest one always stays.
            while (mine.Prints.Count > Keep) mine.Prints.Remove(mine.Prints.Take(mine.Prints.Count - 1).OrderBy(p => p.Seconds).First());
            Save();
        }

        public static void Forget(string name)
        {
            if (All.RemoveAll(k => Names.Same(k.Name, name)) > 0) Save();
        }

        /// <summary>For the program that listens: everybody who is known.</summary>
        public static List<Dictionary<string, object>> ForHelper()
        {
            return All.Select(k => new Dictionary<string, object> { { "name", k.Name }, { "voices", k.Prints.Select(p => p.Voice).ToList() } }).ToList();
        }
    }
}
