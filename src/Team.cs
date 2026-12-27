using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace YTColorSubtitles
{
    /// <summary>What another whisper heard in the place of a word.</summary>
    public class Choice
    {
        /// <summary>The words, or empty when it heard nothing there.</summary>
        public string Text;
        /// <summary>Who heard it.</summary>
        public List<string> By = new List<string>();
    }

    /// <summary>A word that may be wrong, and what else it could be.</summary>
    public class WordMark
    {
        /// <summary>The number of the word in its line. Only words with letters count.</summary>
        public int Word;
        public List<Choice> Choices = new List<Choice>();

        // One mark is "3" or "3:clamps=large-v3,wood%20work=whisper.cpp+second%20try", and there is a space between two of them.
        public override string ToString()
        {
            return Word.ToString(Util.Inv) + (Choices.Count == 0 ? "" : ":" + string.Join(",", Choices.Select(c => Uri.EscapeDataString(c.Text) + "=" + string.Join("+", c.By.Select(Uri.EscapeDataString)))));
        }

        public static string Write(IEnumerable<WordMark> marks)
        {
            string all = marks == null ? "" : string.Join(" ", marks.OrderBy(m => m.Word));
            return all.Length == 0 ? null : all;
        }

        public static List<WordMark> Read(string text)
        {
            List<WordMark> all = new List<WordMark>();
            foreach (string t in (text ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = t.IndexOf(':'), n = Util.ParseInt(colon < 0 ? t : t.Substring(0, colon), -1);
                if (n < 0) continue;
                WordMark m = new WordMark { Word = n };
                if (colon >= 0)
                    foreach (string c in t.Substring(colon + 1).Split(','))
                    {
                        string[] p = c.Split('=');
                        if (p.Length == 2) m.Choices.Add(new Choice { Text = Uri.UnescapeDataString(p[0]), By = p[1].Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList() });
                    }
                all.Add(m);
            }
            return all;
        }
    }

    /// <summary>Everything that one whisper heard.</summary>
    public class Opinion
    {
        public string By;
        public List<SpokenSegment> Heard;
    }

    /// <summary>
    /// Two more whispers that check the words of the first one: whisper.cpp with the large-v3-turbo model, and faster-whisper with large-v3.
    /// Letting all of them vote doesn't make fewer mistakes. But where they don't agree, there is often one: in a story of 379 words with three kinds
    /// of music, two of three were against a word 25 times. 14 of these were wrong, which is more than half of all mistakes, and for 11 somebody had the right word.
    /// </summary>
    public static class Team
    {
        public const string SecondTry = "second try", Cpp = "whisper.cpp", Large = "large-v3";

        public static readonly string CppExe = Path.Combine(SpeechTools.Root, "whisper.cpp", "whisper-cli.exe");
        public const string CppUrl = "https://github.com/ggml-org/whisper.cpp/releases/download/b5907/whisper-bin-x64.zip";
        public const long CppBytes = 9168428;
        public const string CppSha256 = "ecca07b277d943e9b9f4712856a144b857271a6b333104e511e1988e80db582b";
        public static bool HasCpp { get { return File.Exists(CppExe) && File.Exists(Path.Combine(Path.GetDirectoryName(CppExe), "whisper.dll")); } }

        public static readonly SpeechModel Turbo = new SpeechModel { Name = "large-v3-turbo-q5_0", Label = "Turbo", Bytes = 574041195, Sha256 = "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2" };

        public static readonly string LargeFolder = Path.Combine(SpeechTools.Models, "faster-whisper-large-v3");
        private const string LargeUrl = "https://huggingface.co/Systran/faster-whisper-large-v3/resolve/edaa852ec7e145841d8ffdb056a99866b5f0a478/";
        // The big one comes last, so a folder with it is complete.
        internal static readonly SpeechModel[] LargeFiles =
        {
            new SpeechModel { Name = "config.json", Bytes = 2394, Sha256 = "a9306624f5ec14270a014b647e5c316b6e03a662c369758d1b90697a7b0655b9" },
            new SpeechModel { Name = "preprocessor_config.json", Bytes = 340, Sha256 = "7ccc62c6f2765af1f3b46c00c9b5894426835a05021c8b9c01eecb6dfb542711" },
            new SpeechModel { Name = "tokenizer.json", Bytes = 2480617, Sha256 = "6d8cbd7cd0d8d5815e478dac67b85a26bbe77c1f5e0c6d76d1ce2abc0e5f21ca" },
            new SpeechModel { Name = "vocabulary.json", Bytes = 1068114, Sha256 = "c69260f2ab26d659b7c398f9a2b2b48ed0df16c3b47d7326782fd9cba71690c1" },
            new SpeechModel { Name = "model.bin", Bytes = 3087284237, Sha256 = "69f74147e3334731bc3a76048724833325d2ec74642fb52620eda87352e3d4f1" }
        };
        internal static bool IsHere(SpeechModel part) { FileInfo f = new FileInfo(Path.Combine(LargeFolder, part.Name)); return f.Exists && f.Length == part.Bytes; }
        internal static string UrlOf(SpeechModel part) { return LargeUrl + part.Name; }
        public static bool HasLarge { get { return LargeFiles.All(IsHere); } }

        /// <summary>What still has to be downloaded for the team.</summary>
        public static List<string> Missing()
        {
            List<string> list = new List<string>();
            if (!HasCpp) list.Add("whisper.cpp (" + SpeechTools.Size(CppBytes) + ")");
            if (!Turbo.IsHere) list.Add("its turbo model (" + SpeechTools.Size(Turbo.Bytes) + ")");
            if (!HasLarge) list.Add("the large-v3 model (" + SpeechTools.Size(LargeFiles.Where(f => !IsHere(f)).Sum(f => f.Bytes)) + ")");
            return list;
        }

        // ---------------------------------------------------------------- Comparing

        // The same word, written in another way.
        private static readonly Dictionary<string, string> Same = MakeSame();

        private static Dictionary<string, string> MakeSame()
        {
            Dictionary<string, string> d = new Dictionary<string, string> { { "okay", "ok" }, { "mister", "mr" }, { "alright", "allright" }, { "thirty", "30" }, { "forty", "40" }, { "fifty", "50" }, { "sixty", "60" }, { "seventy", "70" }, { "eighty", "80" }, { "ninety", "90" } };
            string[] small = "zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen twenty".Split(' ');
            for (int i = 0; i < small.Length; i++) d[small[i]] = i.ToString(Util.Inv);
            return d;
        }

        private static string Plain(string word)
        {
            string s = new string(word.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()), other;
            return Same.TryGetValue(s, out other) ? other : s;
        }

        private static string Bare(string word) { return Regex.Replace(word, @"^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$", ""); }

        // What an opinion says about a word: the same, something else (or nothing), or null when it can't be trusted there.
        private const string Agrees = "=";
        // So many words in a row without anything in their place mean that a whisper skipped them.
        private const int Skips = 3;

        /// <summary>
        /// Finds out what the other whispers heard in the place of every word, and marks the ones that may be wrong. The second try is the same whisper
        /// with a bit more music, so it is enough alone when the others aren't there.
        /// </summary>
        /// <param name="names">Names that were given as a hint only the first time, so the others can write them a bit differently.</param>
        public static void Check(List<SpokenSegment> first, List<Opinion> others, IEnumerable<string> names = null)
        {
            HashSet<string> known = new HashSet<string>((names ?? new string[0]).SelectMany(n => n.ToLowerInvariant().Split(' ')).Select(n => new string(n.Where(char.IsLetterOrDigit).ToArray())));
            Func<string, string, bool> equal = (p, q) => p == q || (p.Length > 0 && q.Length > 0 && known.Contains(p) && p[0] == q[0] && Finder.Distance(p, q) <= 2);
            List<SpokenWord> words = first.SelectMany(s => s.Words).Where(w => Plain(w.Text).Length > 0).OrderBy(w => w.Start).ToList();
            foreach (SpokenWord w in words) { w.Unsure = false; w.Choices = null; }
            List<string[]> said = others.Select(o => Place(words, o.Heard, equal)).ToList();
            for (int i = 0; i < words.Count; i++)
            {
                List<int> trusted = Enumerable.Range(0, said.Count).Where(k => said[k][i] != null).ToList(), against = trusted.Where(k => said[k][i] != Agrees).ToList();
                if (against.Count == 0) continue;
                // One alone is only enough when it is the second try, and nobody else was there to ask, or only one who agrees.
                if (against.Count < 2 && (trusted.Count > 2 || others[against[0]].By != SecondTry)) continue;
                words[i].Unsure = true;
                words[i].Choices = against.GroupBy(k => said[k][i].ToLowerInvariant()).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Length == 0)
                    .Select(g => new Choice { Text = said[g.First()][i], By = g.Select(k => others[k].By).ToList() }).ToList();
            }
        }

        private static string[] Place(List<SpokenWord> a, List<SpokenSegment> heard, Func<string, string, bool> equal)
        {
            string[] result = new string[a.Count];
            List<string> texts = new List<string>();
            List<double> starts = new List<double>(), ends = new List<double>();
            foreach (SpokenSegment s in heard.OrderBy(x => x.Start))
            {
                if (s.Words.Count == 0) SpeechJob.Spread(s);
                bool begins = true;
                foreach (SpokenWord w in s.Words)
                {
                    // One whisper writes "pick-me-up" and the other "pick me up".
                    foreach (string t in Regex.Split(w.Text, @"(?<=\w)[-\u2013\u2014]+(?=\w)").Select(Bare).Where(t => Plain(t).Length > 0))
                    {
                        // A capital only because a sentence starts is no part of the word.
                        texts.Add(begins && t.Length > 1 && char.IsUpper(t[0]) && !t.Skip(1).Any(char.IsUpper) ? "^" + t : t);
                        starts.Add(w.Start);
                        ends.Add(w.End);
                    }
                    if (Plain(w.Text).Length > 0) begins = false;
                    begins = begins || Regex.IsMatch(w.Text, @"[\.\?!\u2026][""'\u201D\u2019\)]*$");
                }
            }
            // A minute at a time, with some room, because the times of the others are only about right.
            for (int from = 0, to; from < a.Count; from = to)
            {
                to = from;
                while (to < a.Count && a[to].Start < a[from].Start + 60000) to++;
                List<int> near = Enumerable.Range(0, texts.Count).Where(j => ends[j] > a[from].Start - 6000 && starts[j] < a[to - 1].End + 6000).ToList();
                int n = to - from, m = near.Count;
                string[] p = a.GetRange(from, n).Select(w => Plain(w.Text)).ToArray(), q = near.Select(j => Plain(texts[j].TrimStart('^'))).ToArray();
                // A word that isn't there costs more than another word in its place.
                const double Gap = 0.7, Gone = 1.05;
                double[,] d = new double[n + 1, m + 1], cost = new double[n + 1, m + 1];
                // What the other one heard before and after this minute costs nothing.
                for (int i = 1; i <= n; i++) d[i, 0] = i * Gone;
                for (int i = 1; i <= n; i++)
                    for (int j = 1; j <= m; j++)
                    {
                        cost[i, j] = equal(p[i - 1], q[j - 1]) ? 0 : 0.55 + 0.45 * Finder.Distance(p[i - 1], q[j - 1]) / Math.Max(p[i - 1].Length, q[j - 1].Length);
                        d[i, j] = Math.Min(d[i - 1, j - 1] + cost[i, j], Math.Min(d[i - 1, j] + Gone, d[i, j - 1] + Gap));
                    }
                int x = n, y = Enumerable.Range(0, m + 1).OrderBy(j => d[n, j]).ThenByDescending(j => j).First();
                List<string>[] at = Enumerable.Range(0, n).Select(i => new List<string>()).ToArray(), extra = Enumerable.Range(0, n + 1).Select(i => new List<string>()).ToArray();
                bool[] same = new bool[n];
                while (x > 0)
                {
                    if (y > 0 && Math.Abs(d[x, y] - d[x - 1, y - 1] - cost[x, y]) < 1e-9) { same[x - 1] = cost[x, y] == 0; at[x - 1].Add(texts[near[y - 1]]); x--; y--; }
                    else if (y > 0 && Math.Abs(d[x, y] - d[x, y - 1] - Gap) < 1e-9) { extra[x].Insert(0, texts[near[y - 1]]); y--; }
                    else x--;
                }
                // When most of a whole minute is different, this whisper went wrong there, and that says nothing.
                if (n >= 12 && same.Count(z => !z) * 10 > n * 6) continue;
                // "wood work" in the place of "woodwork": the word that is too many belongs to the one next to it.
                for (int i = 0; i <= n; i++)
                {
                    if (extra[i].Count == 0 || extra[i].Count > 3) continue;
                    if (i > 0 && !same[i - 1]) at[i - 1].AddRange(extra[i]);
                    else if (i < n && !same[i]) at[i].InsertRange(0, extra[i]);
                }
                // Nothing for many words in a row: it jumped over that part, for example because of loud music. That says nothing about the words.
                bool[] skipped = new bool[n];
                for (int i = 0, j; i < n; i = j + 1)
                {
                    j = i;
                    while (j < n && at[j].Count == 0) j++;
                    if (j - i >= Skips) for (int k = i; k < j; k++) skipped[k] = true;
                }
                for (int i = 0; i < n; i++)
                {
                    if (skipped[i]) continue;
                    bool small = a[from + i].Text.Any(char.IsLetter) && char.IsLower(a[from + i].Text.First(char.IsLetter));
                    result[from + i] = same[i] || Plain(string.Concat(at[i])) == p[i] ? Agrees : string.Join(" ", at[i].Select(t => t[0] != '^' ? t : small && !t.StartsWith("^I'") ? char.ToLowerInvariant(t[1]) + t.Substring(2) : t.Substring(1)));
                }
            }
            return result;
        }
    }

    public partial class SpeechJob
    {
        /// <summary>Asks the two other whispers. One that doesn't work is left out, because the subtitles are fine without it.</summary>
        private List<Opinion> AskTeam(string wav, string language, double seconds, SpeechResult result, double from, double to)
        {
            List<Opinion> all = new List<Opinion>();
            double middle = from + (to - from) * 0.42;
            Func<string, Func<List<SpokenSegment>>, bool> ask = (by, listen) =>
            {
                Stop();
                try { all.Add(new Opinion { By = by, Heard = listen() }); return true; }
                catch (SpeechException ex)
                {
                    result.Note = (result.Note + " " + by + " couldn't help (" + ex.Message + ").").Trim();
                    return false;
                }
            };
            ask(Team.Cpp, () => RunCpp(wav, language, seconds, from, middle));
            // The sound with a bit more music, so that they don't all make the same mistakes.
            ask(Team.Large, () => RunLarge(_second != null && File.Exists(_second) ? _second : wav, language, middle, to));
            Stop();
            return all;
        }

        internal static void Spread(SpokenSegment s) { SetWords(s, null); }

        /// <summary>A path as seen from the work folder. So a user name with an accent isn't in it, which not every program can read.</summary>
        private string Near(string file)
        {
            string[] here = _work.TrimEnd('\\').Split('\\'), there = Path.GetFullPath(file).Split('\\');
            int same = 0;
            while (same < here.Length && same < there.Length - 1 && string.Equals(here[same], there[same], StringComparison.OrdinalIgnoreCase)) same++;
            return same == 0 ? file : string.Concat(Enumerable.Repeat("..\\", here.Length - same)) + string.Join("\\", there.Skip(same));
        }

        private List<SpokenSegment> RunCpp(string wav, string language, double seconds, double from, double to)
        {
            const string Text = "whisper.cpp checks the words";
            if (!Team.HasCpp)
            {
                string zip = Path.Combine(_work, "whispercpp.zip"), dir = Path.GetDirectoryName(Team.CppExe);
                Download(Team.CppUrl, zip, Team.CppBytes, Team.CppSha256, "Downloading whisper.cpp");
                Directory.CreateDirectory(dir);
                // Only what is needed to listen. There are games and tests in it too.
                using (ZipArchive a = ZipFile.OpenRead(zip))
                    foreach (ZipArchiveEntry e in a.Entries.Where(x => Regex.IsMatch(x.Name, @"^(whisper-cli\.exe|whisper\.dll|ggml[\w-]*\.dll)$")).OrderBy(x => x.Name == "whisper-cli.exe"))
                        e.ExtractToFile(Path.Combine(dir, e.Name), true);
            }
            // On a fresh Windows it wouldn't start without these.
            NewPc.BringRuntime(Path.GetDirectoryName(Team.CppExe));
            if (!Team.Turbo.IsHere) Download(string.Format(SpeechTools.ModelUrl, Team.Turbo.Name), Team.Turbo.File, Team.Turbo.Bytes, Team.Turbo.Sha256, "Downloading the turbo model");
            Say(from, Text);
            List<string> tail = new List<string>();
            string answer = Path.Combine(_work, "cpp");
            int code = Start(Team.CppExe, "-m " + Quote(Near(Team.Turbo.File)) + " -f " + Quote(Near(wav)) + " -l " + language + " -t " + Math.Max(2, Environment.ProcessorCount / 2) + " -mc 0 -osrt -of cpp -np", l =>
            {
                Match m = Regex.Match(l, @"--> (\d+:\d+:\d+\.\d+)\]");
                long ms;
                if (m.Success && Util.TryTime(m.Groups[1].Value, out ms)) Say(from + (to - from) * Math.Min(1, ms / 1000.0 / seconds), Text);
            }, tail);
            Stop();
            if (code != 0 || !File.Exists(answer + ".srt")) throw new SpeechException(tail.LastOrDefault(l => l.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 || l.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0) ?? "It stopped with code " + code);
            return JoinHyphens(ReadSrt(File.ReadAllText(answer + ".srt", Encoding.UTF8), seconds));
        }

        private List<SpokenSegment> RunLarge(string wav, string language, double from, double to)
        {
            Directory.CreateDirectory(Team.LargeFolder);
            foreach (SpeechModel part in Team.LargeFiles.Where(f => !Team.IsHere(f))) Download(Team.UrlOf(part), Path.Combine(Team.LargeFolder, part.Name), part.Bytes, part.Sha256, "Downloading the large-v3 model");
            string job = Path.Combine(_work, "hear.json"), answer = Path.Combine(_work, "hear-result.json");
            File.WriteAllText(job, _json.Serialize(new Dictionary<string, object> { { "audio", wav }, { "out", answer }, { "models", SpeechTools.Models }, { "folder", Team.LargeFolder }, { "language", language } }), new UTF8Encoding(false));
            Dictionary<string, object> json = Ask("hear", job, answer, from, to);
            return JoinHyphens(((IEnumerable)json["segments"]).Cast<Dictionary<string, object>>().Select(s => new SpokenSegment { Start = Num(s["start"]) * 1000, End = Num(s["end"]) * 1000, Text = Regex.Replace((string)s["text"], @"\s+", " ").Trim() }).Where(s => !IsNoise(s.Text)).ToList());
        }
    }
}