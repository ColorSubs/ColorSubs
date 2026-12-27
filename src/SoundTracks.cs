using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace YTColorSubtitles
{
    /// <summary>One of the sounds in a video, for example the English one.</summary>
    public class SoundTrack
    {
        /// <summary>Its place among the sounds of the file, from 0.</summary>
        public int Number;
        /// <summary>Three letters like "eng", or empty.</summary>
        public string Language = "";
        public string Title = "", Kind = "";
        public bool IsDefault;

        // Some languages have two codes of three letters, and Windows only knows one.
        private static readonly Dictionary<string, string> Other = "ger deu fre fra chi zho ice isl dut nld cze ces gre ell per fas rum ron slo slk alb sqi arm hye baq eus bur mya geo kat mac mkd may msa wel cym"
            .Split(' ').Select((x, i) => new { x, i }).GroupBy(p => p.i / 2).ToDictionary(g => g.First().x, g => g.Last().x);

        public string LanguageName
        {
            get
            {
                string code = Other.ContainsKey(Language) ? Other[Language] : Language;
                CultureInfo c = code.Length == 3 && code != "und" ? CultureInfo.GetCultures(CultureTypes.NeutralCultures).FirstOrDefault(x => x.ThreeLetterISOLanguageName == code && x.Parent.Equals(CultureInfo.InvariantCulture)) : null;
                return c == null ? "" : c.EnglishName;
            }
        }

        public string Label
        {
            get
            {
                string name = LanguageName;
                if (name.Length == 0) name = Title.Length > 0 ? Title : "Sound " + (Number + 1);
                else if (Title.Length > 0 && Title.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) name += ", " + (Title.Length > 24 ? Title.Substring(0, 24) : Title);
                return name + (Kind.Length > 0 ? " (" + Kind + ")" : "");
            }
        }
    }

    /// <summary>
    /// A video can have more than one sound, like English and Spanish. This finds them and remembers which one the user wants:
    /// for this file, and the language for all the next ones.
    /// </summary>
    public static class SoundTracks
    {
        private static readonly Dictionary<string, List<SoundTrack>> Known = new Dictionary<string, List<SoundTrack>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> Picked = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly Regex Line = new Regex(@"^\s*Stream #\d+:\d+(?:\[0x\w+\])?(?:\((?<language>\w{2,3})\))?: Audio: (?<rest>.*)$");

        /// <summary>The language of three letters that was picked the last time. The app keeps it in its settings.</summary>
        public static Func<string> Wanted = () => "";
        public static Action<string> Want = l => { };

        private static string Key(string media)
        {
            FileInfo f = new FileInfo(media);
            return f.FullName + "|" + (f.Exists ? f.Length + "|" + f.LastWriteTimeUtc.Ticks : "");
        }

        /// <summary>Reads what ffmpeg says about a file.</summary>
        public static List<SoundTrack> Parse(IEnumerable<string> lines)
        {
            List<SoundTrack> all = new List<SoundTrack>();
            SoundTrack now = null;
            foreach (string l in lines)
            {
                Match m = Line.Match(l);
                if (m.Success)
                {
                    string rest = m.Groups["rest"].Value;
                    Match kind = Regex.Match(rest, @"\b(mono|stereo|[2-7]\.[0-2])\b");
                    now = new SoundTrack { Number = all.Count, Language = m.Groups["language"].Value.ToLowerInvariant(), Kind = kind.Value, IsDefault = rest.Contains("(default)") };
                    if (now.Language == "und") now.Language = "";
                    all.Add(now);
                    continue;
                }
                if (Regex.IsMatch(l, @"^\s*Stream #")) now = null;
                Match t = Regex.Match(l, @"^\s+title\s+: (.+)$");
                if (t.Success && now != null && now.Title.Length == 0) now.Title = t.Groups[1].Value.Trim();
            }
            return all;
        }

        /// <summary>All the sounds in a file. Blocks for a moment the first time, so it belongs on a background thread.</summary>
        public static List<SoundTrack> Of(string media)
        {
            string key = Key(media);
            lock (Known) { List<SoundTrack> k; if (Known.TryGetValue(key, out k)) return k; }
            List<SoundTrack> found = new List<SoundTrack>();
            string ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe");
            try
            {
                if (ffmpeg != null) found = Parse(Ask(ffmpeg, "-nostdin -hide_banner -i \"" + media + "\"", true));
                else if (File.Exists(SpeechTools.Python))
                    found = Ask(SpeechTools.Python, "-I -X utf8 \"" + SpeechJob.HelperFile() + "\" tracks \"" + media + "\"", false).Where(l => l.StartsWith("@@t ")).Select(l => l.Substring(4).Split('|')).Where(p => p.Length == 4)
                        .Select((p, i) => new SoundTrack { Number = i, Language = p[0] == "und" ? "" : p[0], Title = p[1], Kind = p[2], IsDefault = p[3] == "1" }).ToList();
            }
            // Then there is only the one that everybody hears.
            catch (System.ComponentModel.Win32Exception) { }
            catch (IOException) { }
            lock (Known) Known[key] = found;
            return found;
        }

        private static List<string> Ask(string exe, string args, bool errors)
        {
            List<string> lines = new List<string>();
            ProcessStartInfo si = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = errors, RedirectStandardOutput = !errors };
            if (errors) si.StandardErrorEncoding = Encoding.UTF8; else si.StandardOutputEncoding = Encoding.UTF8;
            using (Process p = Process.Start(si))
            {
                string l;
                StreamReader r = errors ? p.StandardError : p.StandardOutput;
                while ((l = r.ReadLine()) != null) lines.Add(l);
                p.WaitForExit();
            }
            return lines;
        }

        /// <summary>The one Windows plays by itself.</summary>
        public static int Played(List<SoundTrack> all) { SoundTrack d = all.FirstOrDefault(t => t.IsDefault); return d == null ? 0 : d.Number; }

        /// <summary>The one to listen to: what was picked for this file, the language that was picked before, the language of this PC, or the normal one.</summary>
        public static int Chosen(string media)
        {
            List<SoundTrack> all = Of(media);
            if (all.Count < 2) return 0;
            int n;
            lock (Known) if (Picked.TryGetValue(Key(media), out n) && n < all.Count) return n;
            foreach (string want in new[] { Wanted(), CultureInfo.CurrentUICulture.ThreeLetterISOLanguageName })
            {
                SoundTrack t = all.FirstOrDefault(x => want.Length > 0 && x.Language == want);
                if (t != null) return t.Number;
            }
            return Played(all);
        }

        public static void Choose(string media, int number)
        {
            List<SoundTrack> all = Of(media);
            if (number < 0 || number >= all.Count) return;
            lock (Known) Picked[Key(media)] = number;
            if (all[number].Language.Length > 0) Want(all[number].Language);
        }

        /// <summary>For ffmpeg: takes the chosen sound. Empty when there is only one.</summary>
        public static string Map(string media) { return Of(media).Count < 2 ? "" : "-map 0:a:" + Chosen(media).ToString(Util.Inv) + " "; }

        /// <summary>For the names of files that belong to one sound of a video. It never waits: as long as nobody looked into the file, it is the normal sound.</summary>
        public static string Mark(string media)
        {
            lock (Known) if (!Known.ContainsKey(Key(media))) return "";
            List<SoundTrack> all = Of(media);
            int n = all.Count < 2 ? 0 : Chosen(media);
            return all.Count < 2 || n == Played(all) ? "" : "|sound" + n;
        }
    }
}
