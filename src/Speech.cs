using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace YTColorSubtitles
{
    /// <summary>
    /// Const-me/Whisper writes down the words on the graphics card, WhisperX finds the exact time of every word on the processor.
    /// </summary>
    public enum SpeechEngine { Both, WhisperX, ConstMe }

    public class SpeechModel
    {
        public string Name, Label, Sha256;
        public long Bytes;
        public string File { get { return Path.Combine(SpeechTools.Models, "ggml-" + Name + ".bin"); } }
        public bool IsHere { get { FileInfo f = new FileInfo(File); return f.Exists && f.Length == Bytes; } }
    }

    /// <summary>A word with its place in the video, in milliseconds.</summary>
    public class SpokenWord
    {
        public string Text;
        public bool Space;
        public double Start, End;
        /// <summary>The number of the person who says it, or -1 when nobody listened for that.</summary>
        public int Who = -1;
        /// <summary>True when it was heard differently the second time, so it may be wrong.</summary>
        public bool Unsure;
        /// <summary>What the others heard in its place, when it may be wrong.</summary>
        public List<Choice> Choices;
        /// <summary>How well the word fits to the sound, from 0 to 1, or -1 when nobody measured it.</summary>
        public double Score = -1;
        /// <summary>How many seconds one sound in the word is held, or 0 when it is said normally.</summary>
        public double Held;
    }

    public class SpokenSegment
    {
        public double Start, End;
        public string Text;
        public List<SpokenWord> Words = new List<SpokenWord>();
        /// <summary>True when the word times were measured, false when they are only an even spread.</summary>
        public bool Timed;
        /// <summary>The number of the person who is talking. Person 0 talks the most. -1 means unknown.</summary>
        public int Who = -1;
        /// <summary>True in a part of the video where somebody sings.</summary>
        public bool Sung;
        /// <summary>How sure it is that this is shouted, from 0 to 1.</summary>
        public double Shout;
        /// <summary>True when it is whispered, or said very quietly.</summary>
        public bool Whisper;
    }

    /// <summary>One finished subtitle.</summary>
    public class SpokenLine
    {
        public long Start, End;
        public string Text;
        public List<WordTime> Words;
        public int Who = -1;
        /// <summary>The piece of speech it was cut from.</summary>
        public SpokenSegment From;
        /// <summary>The words with letters that may be wrong, by their number in the line.</summary>
        public List<int> Unsure;
        /// <summary>What else these words could be, by their number in the line.</summary>
        public Dictionary<int, List<Choice>> Choices = new Dictionary<int, List<Choice>>();
        /// <summary>The marks in the form in which a subtitle keeps them.</summary>
        public string Marks { get { return Unsure == null ? null : WordMark.Write(Unsure.Select(u => new WordMark { Word = u, Choices = Choices.ContainsKey(u) ? Choices[u] : new List<Choice>() })); } }
    }

    public class SpeechOptions
    {
        public string Media;
        public SpeechEngine Engine;
        public SpeechModel Model;
        /// <summary>A Whisper language code, or empty to find it out.</summary>
        public string Language = "";
        /// <summary>When set, no text is written: the words of these lines are timed instead.</summary>
        public List<SpokenSegment> Match;
        /// <summary>When set, no text is written either: it is only found out who says these lines.</summary>
        public List<SpokenSegment> Paint;
        /// <summary>Find out who is talking.</summary>
        public bool FindPeople { get { return Paint == null && Match == null && (Colors || Dashes); } }
        /// <summary>What to do with that: a color for each person, and a dash where another one starts.</summary>
        public bool Colors, Dashes;
        /// <summary>How many people there are, or 0 to find that out too.</summary>
        public int People;
        public int MaxChars = 42;
        public KaraokeMode Effect;
        /// <summary>Give the new lines the "Color Crew" look.</summary>
        public bool Crew;
        public bool Replace;
        /// <summary>Turn the music down first, to hear the voices better.</summary>
        public bool Clean;
        /// <summary>Listen a second time and mark the words that are different then. Needs Clean and the graphics card.</summary>
        public bool Twice;
        /// <summary>Two more whispers check the words. That takes about as long as the video itself.</summary>
        public bool Team;
        /// <summary>Listen only to this part, in ms. The end is 0 for the whole video.</summary>
        public double From, To;
        /// <summary>In which way to listen to a part: with some music, with all of it, or with nearly none.</summary>
        public int Attempt;
        /// <summary>Also find out where somebody sings or shouts, and which sounds there are.</summary>
        public bool Scene;
        /// <summary>Names that may be said in the video, so they are written the right way.</summary>
        public List<string> Hints = new List<string>();
        internal string Hint
        {
            get
            {
                string all = "";
                foreach (string h in Hints.Select(x => Regex.Replace(x ?? "", "[\"\\r\\n]", " ").Trim()).Where(x => x.Length > 1).Distinct(StringComparer.CurrentCultureIgnoreCase)) { if (all.Length + h.Length > 260) break; all += (all.Length > 0 ? ", " : "") + h; }
                return all.Length == 0 ? "" : "Names: " + all + ".";
            }
        }
        /// <summary>For music videos: the name of a look or empty, notes around every line, and big letters.</summary>
        public bool Song, Notes, Caps;
        public string Look = "";
    }

    public class SpeechResult
    {
        public string Language = "", Note = "";
        /// <summary>How many people were found, 0 when nobody listened for that.</summary>
        public int People;
        public List<SpokenSegment> Segments = new List<SpokenSegment>();
        /// <summary>The sounds besides the words, when somebody asked for them.</summary>
        public List<HeardSound> Sounds = new List<HeardSound>();
        /// <summary>Everybody who was found, in the order of their numbers.</summary>
        public List<HeardPerson> Persons = new List<HeardPerson>();
    }

    public class SpeechException : Exception { public SpeechException(string message) : base(message) { } }

    /// <summary>Where the speech programs live, and how they get there.</summary>
    public static class SpeechTools
    {
        /// <summary>The folder for everything the app downloads and remembers. The variable is for tests that need an empty one, like on a new PC.</summary>
        public static readonly string Root = Environment.GetEnvironmentVariable("YTCOLORSUBTITLES_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ytcolorsubtitles");
        public static readonly string Models = Path.Combine(Root, "models");
        public static readonly string ConstMeExe = Path.Combine(Root, "const-me", "main.exe");
        public static readonly string WhisperXDir = Path.Combine(Root, "whisperx");
        public static readonly string Python = Path.Combine(WhisperXDir, "Scripts", "python.exe");
        private static readonly string ReadyFile = Path.Combine(WhisperXDir, "ready.txt");
        public const string WhisperXVersion = "3.8.6";

        public const string ConstMeUrl = "https://github.com/Const-me/Whisper/releases/download/1.12.0/cli.zip";
        public const long ConstMeBytes = 377919;
        public const string ConstMeSha256 = "baa9b70c824e50fe91f1858006a24b870b7637135659f17fc42beb1af57bd447";
        public const string ModelUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-{0}.bin";

        // Recognizes voices: WeSpeaker ResNet34-LM trained on VoxCeleb (CC BY 4.0), from the sherpa-onnx collection.
        public static readonly string VoicesFile = Path.Combine(Models, "voices-resnet34-lm.onnx");
        public const string VoicesUrl = "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/wespeaker_en_voxceleb_resnet34_LM.onnx";
        public const long VoicesBytes = 26530589;
        public const string VoicesSha256 = "ce2c5db3fb2c438f1d58de35577c951bc27ea0d41ef74968de4a480a1a59e39b";
        public static bool HasVoices { get { FileInfo f = new FileInfo(VoicesFile); return f.Exists && f.Length == VoicesBytes; } }

        // Turns the music down: Hybrid Demucs by Meta (MIT), in the form of torchaudio.
        public static readonly string SeparatorFile = Path.Combine(Models, "hdemucs_high_trained.pt");
        public const string SeparatorUrl = "https://download.pytorch.org/torchaudio/models/hdemucs_high_trained.pt";
        public const long SeparatorBytes = 334697255;
        public const string SeparatorSha256 = "a004b2790d73ffeaa535db458a1a79b539dfdbafbccc31f275d07e632ebd7816";
        public static bool HasSeparator { get { FileInfo f = new FileInfo(SeparatorFile); return f.Exists && f.Length == SeparatorBytes; } }

        public static readonly SpeechModel[] AllModels =
        {
            new SpeechModel { Name = "base", Label = "Quick draft", Bytes = 147951465, Sha256 = "60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe" },
            new SpeechModel { Name = "small", Label = "Good", Bytes = 487601967, Sha256 = "1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b" },
            new SpeechModel { Name = "medium", Label = "Better", Bytes = 1533763059, Sha256 = "6c14d5adee5f86394037b4e4e8b59f1673b6cee10e3cf0b11bbdbee79c156208" },
            new SpeechModel { Name = "large-v2", Label = "Best", Bytes = 3094623691, Sha256 = "9a423fe4d40c82774b6af34115b8b935f34152246eb19e80e376071d3f999487" }
        };

        /// <summary>Languages Whisper knows. A star marks the ones WhisperX has a word timing model for.</summary>
        public static readonly string[] Languages =
        {
            "en*English", "ar*Arabic", "eu*Basque", "bg Bulgarian", "ca*Catalan", "zh*Chinese", "hr*Croatian", "cs*Czech", "da*Danish", "nl*Dutch", "et Estonian",
            "fi*Finnish", "fr*French", "gl*Galician", "ka*Georgian", "de*German", "el*Greek", "he*Hebrew", "hi*Hindi", "hu*Hungarian", "is Icelandic", "id*Indonesian",
            "it*Italian", "ja*Japanese", "ko*Korean", "lv*Latvian", "lt Lithuanian", "ms Malay", "ml*Malayalam", "nn*Norwegian Nynorsk", "no*Norwegian", "fa*Persian",
            "pl*Polish", "pt*Portuguese", "ro*Romanian", "ru*Russian", "sr Serbian", "sk*Slovak", "sl*Slovenian", "es*Spanish", "sw Swahili", "sv*Swedish", "tl*Tagalog",
            "ta Tamil", "te*Telugu", "th Thai", "tr*Turkish", "uk*Ukrainian", "ur*Urdu", "vi*Vietnamese"
        };

        public static string LanguageName(string code)
        {
            string l = Languages.FirstOrDefault(x => x.StartsWith(code + "*") || x.StartsWith(code + " "));
            return l == null ? code : l.Substring(code.Length + 1);
        }

        /// <summary>False for the few languages WhisperX can't time words in.</summary>
        public static bool CanTime(string code) { return !Languages.Any(l => l.StartsWith(code + " ")); }

        /// <summary>WhisperX downloads one word timing model per language. These are their sizes.</summary>
        public static long TimingBytes(string code)
        {
            switch (code)
            {
                case "en": case "fr": case "de": case "es": case "it": case "vi": return 380000000;
                case "no": case "nn": return 3850000000;
                default: return 1260000000;
            }
        }

        private static string TimingMark(string code) { return Path.Combine(Models, "timing-" + code + ".ok"); }
        public static bool HasTiming(string code) { return File.Exists(TimingMark(code)); }
        public static void MarkTiming(string code) { File.WriteAllText(TimingMark(code), "The word timing model for " + LanguageName(code) + " is downloaded."); }

        public static bool HasConstMe { get { return File.Exists(ConstMeExe) && File.Exists(Path.Combine(Root, "const-me", "Whisper.dll")); } }
        public static bool HasWhisperX { get { return File.Exists(ReadyFile) && File.Exists(Python); } }
        public static void MarkWhisperXReady() { File.WriteAllText(ReadyFile, "WhisperX " + WhisperXVersion); }

        public static string FindOnPath(string exe)
        {
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    string p = Path.Combine(dir.Trim().Trim('"'), exe);
                    if (dir.Trim().Length > 0 && File.Exists(p)) return p;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        public static string Size(long bytes)
        {
            return bytes < 1000000 ? "less than 1 MB" : bytes < 1000000000 ? Math.Round(bytes / 1000000.0).ToString(Util.Inv) + " MB" : (bytes / 1000000000.0).ToString("0.0", Util.Inv) + " GB";
        }

        /// <summary>What a choice still has to download, for example "Better model (1.5 GB)".</summary>
        public static List<string> Missing(SpeechOptions o)
        {
            List<string> list = new List<string>();
            bool constMe = o.Match == null && o.Paint == null && o.Engine != SpeechEngine.WhisperX;
            if (constMe && !HasConstMe) list.Add("Const-me's Whisper (" + Size(ConstMeBytes) + ")");
            if (constMe && !o.Model.IsHere) list.Add("the \"" + o.Model.Label + "\" speech model (" + Size(o.Model.Bytes) + ")");
            if (o.Engine == SpeechEngine.WhisperX && o.Match == null && o.Paint == null && !Directory.Exists(Path.Combine(Models, "models--Systran--faster-whisper-" + o.Model.Name)))
                list.Add("the \"" + o.Model.Label + "\" speech model (" + Size(o.Model.Bytes) + ")");
            bool whisperX = o.Match != null || o.Engine != SpeechEngine.ConstMe, people = o.FindPeople || o.Paint != null;
            if ((whisperX || people) && !HasWhisperX && !File.Exists(Python)) list.Add(NewPc.Name);
            if (people && !HasVoices) list.Add("the voice model (" + Size(VoicesBytes) + ")");
            if (o.Clean && !HasWhisperX && !File.Exists(Python) && !whisperX && !people) list.Add(NewPc.Name);
            if (o.Team && whisperX && o.Match == null && o.Paint == null) list.AddRange(YTColorSubtitles.Team.Missing());
            if (o.Clean && !HasSeparator) list.Add("the model that turns the music down (" + Size(SeparatorBytes) + ")");
            if (whisperX && o.Paint == null && o.Language.Length > 0 && CanTime(o.Language) && !HasTiming(o.Language))
                list.Add("the word timing model for " + LanguageName(o.Language) + " (" + Size(TimingBytes(o.Language)) + ")");
            return list;
        }
    }

    /// <summary>One run of speech to text. Run() blocks, so it belongs on a background thread.</summary>
    public partial class SpeechJob
    {
        private readonly object _lock = new object();
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
        private Process _process;
        private volatile bool _cancelled;
        private string _work;

        /// <summary>Percent done (or -1 when unknown) and what is happening. Raised on background threads.</summary>
        public Action<double, string> Progress;
        /// <summary>Every line as soon as it is heard, for somebody who watches. Raised on background threads.</summary>
        public Action<string> Heard;
        public bool Cancelled { get { return _cancelled; } }

        private double _top;
        /// <summary>The part of the bar that the steps of now fill.</summary>
        private double _barFrom, _barPart = 1, _outerFrom, _outerPart = 1;
        private string _where = "";

        /// <summary>For many videos in a row: this is number n, counted from 0.</summary>
        public void PartOf(int n, int all, string where)
        {
            _outerFrom = 100.0 * n / all;
            _outerPart = 1.0 / all;
            _barFrom = 0;
            _barPart = 1;
            _where = where;
            _top = _outerFrom;
        }

        private void Say(double percent, string text)
        {
            if (percent >= 0) percent = _outerFrom + _outerPart * (_barFrom + percent * _barPart);
            // Both programs report a little out of order now and then. The bar should never jump back.
            if (percent >= 0) percent = _top = Math.Max(_top, percent);
            if (Progress != null) Progress(percent, _where + text);
        }
        private void Stop() { if (_cancelled) throw new OperationCanceledException(); }

        public void Cancel()
        {
            _cancelled = true;
            lock (_lock) Kill(_process);
        }

        private static void Kill(Process p)
        {
            try { if (p != null && !p.HasExited) p.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        public SpeechResult Run(SpeechOptions o)
        {
            if (!File.Exists(o.Media)) throw new SpeechException("The video or sound file isn't there anymore: " + o.Media);
            return InWork(() => RunSteps(o));
        }

        /// <summary>Does something with a folder for temporary files, which is gone afterwards.</summary>
        private T InWork<T>(Func<T> act)
        {
            Directory.CreateDirectory(SpeechTools.Models);
            _work = Path.Combine(WorkFolder, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_work);
            try { return act(); }
            finally
            {
                try { Directory.Delete(_work, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private SpeechResult RunSteps(SpeechOptions o)
        {
            if (o.Paint != null)
            {
                EnsureWhisperX();
                SpeechResult painted = new SpeechResult { Segments = o.Paint };
                FindPeople(painted, o.Clean ? TurnMusicDown(o.Media, painted) ?? MakeWav(o.Media, true) : MakeWav(o.Media, true), o, 5);
                return painted;
            }
            bool matching = o.Match != null, constMe = !matching && o.Engine != SpeechEngine.WhisperX;
            bool whisperX = matching || o.Engine != SpeechEngine.ConstMe;
            if (!whisperX && o.Language.Length == 0) throw new SpeechException("Pick the language first. Const-me's Whisper can't find it out by itself.");
            if (constMe)
            {
                if (!SpeechTools.HasConstMe) InstallConstMe();
                if (!o.Model.IsHere) Download(string.Format(SpeechTools.ModelUrl, o.Model.Name), o.Model.File, o.Model.Bytes, o.Model.Sha256, "Downloading the \"" + o.Model.Label + "\" speech model");
            }
            if (whisperX || o.FindPeople) EnsureWhisperX();
            bool team = o.Team && whisperX && o.To <= 0;
            double textDone = team ? 20 : o.FindPeople ? 45 : 60, teamDone = team ? 66 : textDone, allDone = o.FindPeople ? team ? 84 : 72 : 99;

            SpeechResult result = new SpeechResult { Language = o.Language };
            string wav = (o.Clean ? TurnMusicDown(o.Media, result) : null) ?? MakeWav(o.Media, whisperX);
            if (o.To > 0)
            {
                string whole = o.Attempt == 0 && _second != null && File.Exists(_second) ? _second : o.Attempt == 1 && o.Clean ? MakeWav(o.Media, whisperX) : wav, part = Path.Combine(_work, "part.wav");
                JoinHoles(whole, part, new List<Hole> { new Hole { Start = o.From, End = o.To } });
                wav = part;
            }
            double seconds = Math.Max(0.1, (new FileInfo(wav).Length - 44) / 32000.0);
            if (result.Language.Length == 0 && (matching || constMe))
            {
                Dictionary<string, object> found = Helper("detect", wav, o, "", null, 5, 15);
                result.Language = (string)found["language"];
                Stop();
            }

            if (matching)
            {
                Dictionary<string, object> json = Helper("align", wav, o, result.Language, o.Match, 15, 99);
                result.Segments = ReadSegments(json, o.Match);
                if (!(bool)json["timed"]) result.Note = NoTiming(result.Language);
                return result;
            }

            _hint = o.Hint;
            List<SpokenSegment> heard = null, opinion = null;
            List<Opinion> others = new List<Opinion>();
            if (constMe)
            {
                try
                {
                    heard = RunConstMe(wav, o.Model, result.Language, seconds, whisperX ? textDone : allDone, o.To > 0 && o.Attempt < 2, o.To > 0 ? "Listening to this part" : null);
                    Stop();
                    if (o.To <= 0) heard = ListenAgain(wav, heard, o.Model, result.Language, seconds);
                    if (o.Twice && whisperX && _second != null && File.Exists(_second) && heard.Count > 0)
                    {
                        Stop();
                        opinion = RunConstMe(_second, o.Model, result.Language, seconds, 0, true, "Listening a second time, to find words that may be wrong");
                    }
                }
                catch (SpeechException ex)
                {
                    if (!whisperX) throw;
                    result.Note = "The graphics card engine didn't work (" + ex.Message + "), so WhisperX did all of it.";
                }
                Stop();
            }
            if (heard == null)
            {
                Dictionary<string, object> json = Helper("transcribe", wav, o, result.Language, null, constMe ? 15 : 5, team ? 30 : allDone);
                result.Language = (string)json["language"];
                result.Segments = ReadSegments(json, null);
                if (!(bool)json["timed"] && result.Segments.Count > 0) result.Note = NoTiming(result.Language);
            }
            else if (whisperX && heard.Count > 0)
            {
                if (team) others = AskTeam(wav, result.Language, seconds, result, textDone, teamDone);
                Dictionary<string, object> json = Helper("align", wav, o, result.Language, heard, teamDone, allDone);
                result.Segments = ReadSegments(json, heard);
                if (!(bool)json["timed"]) result.Note = NoTiming(result.Language);
            }
            else
            {
                foreach (SpokenSegment s in heard) SetWords(s, null);
                result.Segments = heard;
            }
            result.Segments = result.Segments.Where(s => !IsNoise(s.Text)).OrderBy(s => s.Start).ToList();
            if (o.To > 0)
            {
                foreach (SpokenSegment s in result.Segments)
                {
                    s.Start += o.From;
                    s.End += o.From;
                    foreach (SpokenWord w in s.Words) { w.Start += o.From; w.End += o.From; }
                }
                // A tenth of a second of the neighbours is in it too.
                result.Segments = result.Segments.Where(s => s.End > o.From + 350 && s.Start < o.To - 350).ToList();
            }
            if (heard == null && team && result.Segments.Count > 0) others = AskTeam(wav, result.Language, seconds, result, 30, allDone);
            if (opinion != null) others.Insert(0, new Opinion { By = YTColorSubtitles.Team.SecondTry, Heard = opinion });
            if (others.Count > 0) YTColorSubtitles.Team.Check(result.Segments, others, o.Hints);
            if (o.Scene && whisperX && result.Segments.Count > 0)
            {
                try { HearScene(o.Clean ? MakeWav(o.Media, true) : wav, o.Clean ? wav : null, result, o, allDone - 12, allDone); }
                catch (SpeechException ex) { result.Note = (result.Note + " The sounds and songs couldn't be found (" + ex.Message + ").").Trim(); }
            }
            if (o.FindPeople && result.Segments.Count > 0)
            {
                try
                {
                    FindPeople(result, wav, o, allDone);
                    result.Segments = result.Segments.SelectMany(SplitByPerson).ToList();
                }
                catch (SpeechException ex) { result.Note = (result.Note + " The people couldn't be told apart (" + ex.Message + ").").Trim(); }
            }
            return result;
        }

        /// <summary>Fills in who says every segment, and every word when the segments have words.</summary>
        private void FindPeople(SpeechResult r, string wav, SpeechOptions o, double from)
        {
            if (!SpeechTools.HasVoices) Download(SpeechTools.VoicesUrl, SpeechTools.VoicesFile, SpeechTools.VoicesBytes, SpeechTools.VoicesSha256, "Downloading the voice model");
            Dictionary<string, object> json = Helper("who", wav, o, "", r.Segments, from, 99);
            r.People = (int)json["people"];
            r.Persons = ((IEnumerable)json["persons"]).Cast<Dictionary<string, object>>().Select(p => new HeardPerson
            {
                Name = p["name"] as string, Voice = (string)p["voice"], Seconds = Num(p["seconds"]),
                Best = ((IEnumerable)p["best"]).Cast<IEnumerable>().Select(b => b.Cast<object>().Select(x => (long)(Num(x) * 1000)).ToArray()).ToList()
            }).ToList();
            int n = 0;
            foreach (Dictionary<string, object> s in ((IEnumerable)json["segments"]).Cast<Dictionary<string, object>>())
            {
                SpokenSegment seg = r.Segments[n++];
                seg.Who = (int)s["who"];
                int[] words = ((IEnumerable)s["words"]).Cast<int>().ToArray();
                for (int i = 0; i < seg.Words.Count && i < words.Length; i++) seg.Words[i].Who = words[i];
            }
        }

        /// <summary>One piece of text can hold the end of one person and the start of the next. This makes it two.</summary>
        private static IEnumerable<SpokenSegment> SplitByPerson(SpokenSegment seg)
        {
            for (int a = 0, b; a < seg.Words.Count; a = b)
            {
                b = a + 1;
                while (b < seg.Words.Count && seg.Words[b].Who == seg.Words[a].Who) b++;
                if (a == 0 && b == seg.Words.Count) { seg.Who = seg.Words[0].Who; yield return seg; yield break; }
                List<SpokenWord> part = seg.Words.GetRange(a, b - a);
                yield return new SpokenSegment
                {
                    Start = part[0].Start, End = part[part.Count - 1].End, Words = part, Timed = seg.Timed, Who = part[0].Who, Sung = seg.Sung, Shout = seg.Shout, Whisper = seg.Whisper,
                    Text = string.Concat(part.Select((w, i) => w.Text + (w.Space && i < part.Count - 1 ? " " : "")))
                };
            }
        }

        private static string NoTiming(string language)
        {
            return "WhisperX has no word timing for " + SpeechTools.LanguageName(language) + ", so the words are spread evenly over each line.";
        }

        // ---------------------------------------------------------------- The two programs

        /// <summary>Both programs get a plain 16 kHz sound file, made in our own folder so nothing is ever written next to the user's video.</summary>
        private string MakeWav(string media, bool whisperX)
        {
            Say(3, "Getting the sound out of the video");
            string wav = Path.Combine(_work, "audio.wav"), ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe");
            if (ffmpeg != null)
                Start(ffmpeg, "-nostdin -hide_banner -loglevel error -y -i " + Quote(media) + " " + SoundTracks.Map(media) + "-vn -af aresample=async=1:first_pts=0 -ac 1 -ar 16000 -c:a pcm_s16le" + " " + Quote(wav), null, null);
            if (!File.Exists(wav) || new FileInfo(wav).Length <= 44)
            {
                if (!whisperX && !SpeechTools.HasWhisperX)
                {
                    // Const-me's Whisper reads most video files by itself.
                    string copy = Path.Combine(_work, "audio" + Path.GetExtension(media));
                    File.Copy(media, copy, true);
                    return copy;
                }
                string error = "";
                Say(4, "Getting the sound out of the video without ffmpeg");
                int code = Start(SpeechTools.Python, "-I -X utf8 " + Quote(HelperFile()) + " audio " + Quote(media) + " " + Quote(wav) + " " + SoundTracks.Chosen(media), l => { if (l.StartsWith("@@! ")) error = l.Substring(4); }, null);
                if (code != 0) throw new SpeechException("The sound of this file couldn't be read." + (error.Contains("[Errno") ? " It may be damaged, or not a video at all." : " " + error));
            }
            Stop();
            if (new FileInfo(wav).Length < 3200) throw new SpeechException("This file has no sound in it.");
            return wav;
        }

        /// <summary>
        /// Makes a sound file where the voices are much louder than the music, or returns null when that doesn't work. It takes a while, so the last ones are kept:
        /// whoever listens again to the same video doesn't wait twice.
        /// </summary>
        // The same sound with a bit more music in it, and the names for Whisper.
        private string _second, _hint = "";

        /// <summary>Marks the words that were not heard the same way the second time. About half of them are really wrong.</summary>
        /// <param name="names">Names that were given as a hint the first time. The second time they can be written a bit differently.</param>
        public static void Compare(List<SpokenSegment> first, List<SpokenSegment> second, IEnumerable<string> names = null)
        {
            YTColorSubtitles.Team.Check(first, new List<Opinion> { new Opinion { By = YTColorSubtitles.Team.SecondTry, Heard = second } }, names);
        }

        private string TurnMusicDown(string media, SpeechResult result)
        {
            FileInfo source = new FileInfo(media);
            string kept = Path.Combine(VoicesFolder, "voice-" + Hash(source.FullName.ToLowerInvariant() + "|" + source.Length + "|" + source.LastWriteTimeUtc.Ticks + (SoundTracks.Of(media).Count > 1 ? SoundTracks.Mark(media) : "")) + ".wav");
            _second = Path.ChangeExtension(kept, ".b.wav");
            if (File.Exists(kept))
            {
                try { File.SetLastWriteTimeUtc(kept, DateTime.UtcNow); if (File.Exists(_second)) File.SetLastWriteTimeUtc(_second, DateTime.UtcNow); }
                catch (IOException) { }
                return kept;
            }
            const double Part = 0.5;
            try
            {
                EnsureWhisperX();
                if (!SpeechTools.HasSeparator) Download(SpeechTools.SeparatorUrl, SpeechTools.SeparatorFile, SpeechTools.SeparatorBytes, SpeechTools.SeparatorSha256, "Downloading the model that turns the music down");
                _barPart = Part;
                Say(1, "Getting the sound out of the video");
                string stereo = Path.Combine(_work, "stereo.wav"), voice = Path.Combine(_work, "voice.wav"), ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe"), error = "";
                if (ffmpeg != null) Start(ffmpeg, "-nostdin -hide_banner -loglevel error -y -i " + Quote(media) + " " + SoundTracks.Map(media) + "-vn -af aresample=async=1:first_pts=0 -ac 2 -ar 44100 -c:a pcm_s16le " + Quote(stereo), null, null);
                if (!File.Exists(stereo) || new FileInfo(stereo).Length <= 44)
                {
                    int code = Start(SpeechTools.Python, "-I -X utf8 " + Quote(HelperFile()) + " stereo " + Quote(media) + " " + Quote(stereo) + " " + SoundTracks.Chosen(media), l => { if (l.StartsWith("@@! ")) error = l.Substring(4); }, null);
                    if (code != 0) throw new SpeechException("The sound of this file couldn't be read." + (error.Contains("[Errno") ? " It may be damaged, or not a video at all." : " " + error));
                }
                if (new FileInfo(stereo).Length < 18000) throw new SpeechException("This file has no sound in it.");
                string job = Path.Combine(_work, "voice.json"), answer = Path.Combine(_work, "voice-result.json");
                File.WriteAllText(job, _json.Serialize(new Dictionary<string, object> { { "audio", stereo }, { "out", answer }, { "models", SpeechTools.Models }, { "separator", SpeechTools.SeparatorFile }, { "voice", voice }, { "second", voice + ".b" } }), new UTF8Encoding(false));
                Ask("voice", job, answer, 2, 100);
                File.Delete(stereo);
                try
                {
                    Directory.CreateDirectory(VoicesFolder);
                    foreach (FileInfo old in new DirectoryInfo(VoicesFolder).GetFiles("voice-*.wav").OrderByDescending(f => f.LastWriteTimeUtc).Skip(2 * KeepVoices - 2)) old.Delete();
                    if (File.Exists(_second)) File.Delete(_second);
                    File.Move(voice + ".b", _second);
                    File.Move(voice, kept);
                    return kept;
                }
                // It still works from the folder for temporary files.
                catch (IOException) { return File.Exists(kept) ? kept : voice; }
                catch (UnauthorizedAccessException) { return voice; }
            }
            catch (SpeechException ex) { result.Note = "The music couldn't be turned down (" + ex.Message + "), so it listened to everything."; return null; }
            finally { _barFrom = 100 * Part; _barPart = 1 - Part; }
        }

        // Not constants, so the tests have a folder of their own.
        public static string VoicesFolder = Path.Combine(SpeechTools.Root, "voices"), WorkFolder = Path.Combine(SpeechTools.Root, "work");
        private const int KeepVoices = 6;

        private static string Hash(string s)
        {
            using (SHA256 sha = SHA256.Create()) return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(s)).Take(12).Select(b => b.ToString("x2")));
        }

        /// <summary>A part of the sound where nothing was written down although there is something to hear, in ms.</summary>
        private class Hole
        {
            public double Start, End;
            /// <summary>Where it starts in the file with only the holes.</summary>
            public double At;
        }

        private const double LongestHole = 20000;
        // What Whisper likes to write when nobody says anything.
        private static readonly Regex Ghost = new Regex(@"^\W*(thank(s| you)( so much| very much)?( for watching)?|you|bye( bye)?|(please )?(like and )?subscribe|see you( in the)? next (time|video)|(subtitles|captions|transcription) by.*|the end|okay|oh)\W*$", RegexOptions.IgnoreCase);

        /// <summary>
        /// Whisper reads its own last lines to go on in the same way. In songs it can get stuck like that: once it has written "[music]",
        /// it writes nothing else until the end. So the long parts without words are heard again, this time without reading its last lines.
        /// </summary>
        private List<SpokenSegment> ListenAgain(string wav, List<SpokenSegment> heard, SpeechModel model, string language, double seconds)
        {
            List<Hole> holes = FindHoles(wav, heard, seconds * 1000);
            if (holes.Count == 0) return heard;
            string again = Path.Combine(_work, "again.wav");
            JoinHoles(wav, again, holes);
            List<SpokenSegment> more;
            try { more = RunConstMe(again, model, language, (new FileInfo(again).Length - 44) / 32000.0, 0, true); }
            // What was heard the first time is still good.
            catch (SpeechException) { return heard; }
            // Loops that were taken for a hole make room for what was heard now.
            List<SpokenSegment> all = heard.Where(s => !holes.Any(h => s.Start >= h.Start - 1 && s.End <= h.End + 1)).ToList();
            foreach (SpokenSegment s in more)
            {
                Hole h = holes.LastOrDefault(x => s.Start >= x.At - 500);
                if (h == null || Ghost.IsMatch(s.Text)) continue;
                s.Start = Math.Max(h.Start, s.Start - h.At + h.Start);
                s.End = Math.Min(h.End, s.End - h.At + h.Start);
                if (s.End - s.Start >= 100) all.Add(s);
            }
            return all.OrderBy(s => s.Start).ToList();
        }

        private static List<Hole> FindHoles(string wav, List<SpokenSegment> heard, double end)
        {
            // The same line many times in a row is Whisper going around in circles.
            List<SpokenSegment> real = new List<SpokenSegment>();
            for (int a = 0, b; a < heard.Count; a = b)
            {
                b = a + 1;
                while (b < heard.Count && string.Equals(heard[b].Text, heard[a].Text, StringComparison.OrdinalIgnoreCase)) b++;
                real.AddRange(heard.Skip(a).Take(b - a > 8 ? 1 : b - a));
            }
            List<Hole> holes = new List<Hole>();
            double from = 0;
            foreach (double[] s in real.Select(x => new[] { x.Start, x.End }).Concat(new[] { new[] { end, end } }))
            {
                if (s[0] - from >= LongestHole) holes.Add(new Hole { Start = from, End = s[0] });
                from = Math.Max(from, s[1]);
            }
            // One line can also hang over a long part of a song.
            foreach (SpokenSegment s in real) if (s.End - s.Start > 28000 && s.Text.Length < 60) holes.Add(new Hole { Start = s.Start + 4000, End = s.End });
            return holes.Where(h => !IsQuiet(wav, h)).OrderBy(h => h.Start).ToList();
        }

        /// <summary>True when there is nothing to hear, for example in the silent end of a video.</summary>
        private static bool IsQuiet(string wav, Hole h)
        {
            using (FileStream f = File.OpenRead(wav))
            {
                byte[] second = new byte[32000];
                int loud = 0, all = 0;
                for (double t = h.Start; t < h.End; t += 1000)
                {
                    f.Position = 44 + (long)(t / 1000 * 16000) * 2;
                    int n = f.Read(second, 0, second.Length);
                    double sum = 0;
                    for (int i = 0; i + 1 < n; i += 2) { double v = (short)(second[i] | second[i + 1] << 8); sum += v * v; }
                    if (n > 2 && Math.Sqrt(sum / (n / 2)) > 180) loud++;
                    all++;
                }
                return loud < Math.Max(5, all * 0.2);
            }
        }

        /// <summary>Writes only the holes into a new sound file, with a moment of silence after each.</summary>
        private static void JoinHoles(string wav, string path, List<Hole> holes)
        {
            byte[] silence = new byte[64000];
            using (FileStream from = File.OpenRead(wav))
            using (BinaryWriter to = new BinaryWriter(File.Create(path)))
            {
                to.Write(new byte[44]);
                byte[] buffer = new byte[1 << 16];
                foreach (Hole h in holes)
                {
                    h.At = (to.BaseStream.Position - 44) / 32.0;
                    from.Position = Math.Min(from.Length, 44 + (long)(h.Start * 16) * 2);
                    long left = Math.Min(from.Length - from.Position, (long)((h.End - h.Start) * 16) * 2);
                    int n;
                    while (left > 0 && (n = from.Read(buffer, 0, (int)Math.Min(left, buffer.Length))) > 0) { to.Write(buffer, 0, n); left -= n; }
                    to.Write(silence);
                }
                int size = (int)(to.BaseStream.Length - 44);
                to.BaseStream.Position = 0;
                to.Write(Encoding.ASCII.GetBytes("RIFF")); to.Write(size + 36); to.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); to.Write(16);
                to.Write((short)1); to.Write((short)1); to.Write(16000); to.Write(32000); to.Write((short)2); to.Write((short)16);
                to.Write(Encoding.ASCII.GetBytes("data")); to.Write(size);
            }
        }

        /// <param name="fresh">Without reading its own last lines, for songs.</param>
        private List<SpokenSegment> RunConstMe(string wav, SpeechModel model, string language, double seconds, double last, bool fresh, string what = null)
        {
            string Text = what ?? (fresh ? "Listening again where there is music" : "Writing down the words on your graphics card");
            Say(-1, Text);
            string gpu = null;
            Start(SpeechTools.ConstMeExe, "-la", l =>
            {
                // On PCs with two graphics chips, take the real card rather than the small one inside the processor.
                Match m = Regex.Match(l, "^\\s*\"(.*(?:RTX|GTX|Quadro|Radeon (?:RX|Pro|VII)|Arc ).*)\"");
                if (m.Success && gpu == null) gpu = m.Groups[1].Value;
            }, null);
            Stop();
            List<string> tail = new List<string>();
            int code = Start(SpeechTools.ConstMeExe, "-m " + Quote(model.File) + " -f " + Quote(wav) + " -l " + (language == "he" ? "iw" : language) + " -osrt -nc" + (fresh ? " -mc 0" : _hint.Length > 0 ? " --prompt " + Quote(_hint) : "") + (gpu == null ? "" : " -gpu " + Quote(gpu)), l =>
            {
                Match m = Regex.Match(l, @"--> (\d+:\d+:\d+\.\d+)\]");
                long ms;
                if (m.Success && (what == null || what.StartsWith("Listening to this")) && Heard != null)
                {
                    string now = l.Substring(m.Index + m.Length).Trim();
                    if (now.Length > 0 && !IsNoise(now)) Heard(now);
                }
                if (m.Success && !fresh && Util.TryTime(m.Groups[1].Value, out ms)) Say(15 + (last - 15) * Math.Min(1, ms / 1000.0 / seconds), Text);
            }, tail);
            Stop();
            string srt = Path.ChangeExtension(wav, ".srt"), written = "";
            if (code != 0 || !File.Exists(srt))
                throw new SpeechException(tail.LastOrDefault(l => l.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0 || l.IndexOf("unable", StringComparison.OrdinalIgnoreCase) >= 0) ?? "Const-me's Whisper stopped with code " + code);
            written = File.ReadAllText(srt).Replace("\r", "");
            try { File.Delete(srt); }
            catch (IOException) { }
            return JoinHyphens(ReadSrt(written, seconds));
        }

        private static List<SpokenSegment> ReadSrt(string written, double seconds)
        {
            written = written.Replace("\r", "");
            List<SpokenSegment> list = new List<SpokenSegment>();
            foreach (Match m in Regex.Matches(written, @"(\d+:\d+:\d+,\d+) --> (\d+:\d+:\d+,\d+)\n(.*?)(?=\n\n|\n*$)", RegexOptions.Singleline))
            {
                long a, b;
                string text = Regex.Replace(m.Groups[3].Value, @"\s+", " ").Trim();
                if (text.Length == 0 || IsNoise(text) || !Util.TryTime(m.Groups[1].Value, out a) || !Util.TryTime(m.Groups[2].Value, out b) || b <= a) continue;
                list.Add(new SpokenSegment { Start = a, End = Math.Min(b, seconds * 1000), Text = text });
            }
            return list;
        }

        /// <summary>Whisper sometimes cuts a word like "worn-out" between two pieces. The second half would look like somebody else starts to talk.</summary>
        public static List<SpokenSegment> JoinHyphens(List<SpokenSegment> list)
        {
            // Some subtitles that Whisper learned from start with >> when somebody else talks.
            foreach (SpokenSegment s in list) s.Text = Regex.Replace(s.Text, @"^\s*>>+\s*", "");
            // "worn -out" in the middle of a piece is not another person either.
            // And two dashes in front only mean that a sentence goes on.
            foreach (SpokenSegment s in list) s.Text = Regex.Replace(Regex.Replace(s.Text, @"^\s*(-{2,}|\u2014)\s*(?=\S)", ""), @"(?<=[\p{L}\p{N},]) -(?=\p{Ll})", " ");
            for (int i = 1; i < list.Count; i++)
            {
                Match m = Regex.Match(list[i].Text, @"^-(\p{Ll}\S*)(?:\s+|$)");
                if (!m.Success || list[i].Start - list[i - 1].End > 1500 || !Regex.IsMatch(list[i - 1].Text, @"\p{L}$")) continue;
                list[i - 1].Text += "-" + m.Groups[1].Value;
                list[i].Text = list[i].Text.Substring(m.Length);
            }
            return list.Where(s => s.Text.Trim().Length > 0).ToList();
        }

        public static string HelperFile()
        {
            string file = Path.Combine(SpeechTools.Root, "speech_helper.py");
            using (Stream s = typeof(SpeechJob).Assembly.GetManifestResourceStream("speech_helper.py"))
            using (StreamReader r = new StreamReader(s, Encoding.UTF8))
            {
                string text = r.ReadToEnd();
                if (!File.Exists(file) || File.ReadAllText(file) != text) File.WriteAllText(file, text, new UTF8Encoding(false));
            }
            return file;
        }

        private Dictionary<string, object> Helper(string command, string wav, SpeechOptions o, string language, List<SpokenSegment> segments, double from, double to)
        {
            string job = Path.Combine(_work, command + ".json"), answer = Path.Combine(_work, command + "-result.json"), error = null;
            Dictionary<string, object> data = new Dictionary<string, object>
            {
                { "audio", wav }, { "out", answer }, { "language", language }, { "model", o.Model.Name }, { "models", SpeechTools.Models }, { "voices", SpeechTools.VoicesFile }, { "people", o.People }, { "known", command == "who" ? Voices.ForHelper() : null }, { "hint", _hint },
                { "timing", SpeechTools.Languages.Select(l => l.Substring(0, 2)).Where(l => SpeechTools.CanTime(l) && !SpeechTools.HasTiming(l)).ToDictionary(l => l, l => (object)(SpeechTools.LanguageName(l) + " (" + SpeechTools.Size(SpeechTools.TimingBytes(l)) + ")")) },
                { "segments", (segments ?? new List<SpokenSegment>()).Select(s =>
                    {
                        Dictionary<string, object> d = new Dictionary<string, object> { { "start", s.Start / 1000 }, { "end", s.End / 1000 }, { "text", Regex.Replace(s.Text, @"\s+", " ").Trim() } };
                        if (command == "who" && s.Words.Count > 0) d["words"] = s.Words.Select(w => new Dictionary<string, object> { { "start", w.Start / 1000 }, { "end", w.End / 1000 }, { "text", w.Text } }).ToList();
                        return d;
                    }).ToList() }
            };
            File.WriteAllText(job, _json.Serialize(data), new UTF8Encoding(false));
            Say(from, command == "who" ? "Starting to listen for who is talking" : "Starting WhisperX");
            int code = Start(SpeechTools.Python, "-I -X utf8 " + Quote(HelperFile()) + " " + command + " " + Quote(job), l =>
            {
                // A percentage of -1 means it can't tell how long this step takes.
                Match m = Regex.Match(l, @"^@@(-?\d+) (.*)$");
                int done;
                if (m.Success && int.TryParse(m.Groups[1].Value, out done)) Say(done < 0 ? -1 : from + (to - from) * done / 100.0, m.Groups[2].Value);
                else if (l.StartsWith("@@! ")) error = l.Substring(4);
            }, null);
            Stop();
            if (code != 0 || !File.Exists(answer)) throw new SpeechException("WhisperX stopped. " + (error ?? "Code " + code));
            Dictionary<string, object> result = (Dictionary<string, object>)_json.DeserializeObject(File.ReadAllText(answer, Encoding.UTF8));
            object timed;
            if (result.TryGetValue("timed", out timed) && (bool)timed) SpeechTools.MarkTiming((string)result["language"]);
            return result;
        }

        /// <summary>Starts a program without a window and waits for it. Its last lines of error output end up in "tail".</summary>
        private int Start(string exe, string args, Action<string> line, List<string> tail) { return Start(exe, args, line, tail, null, null); }

        /// <param name="settings">Environment variables for this program.</param>
        /// <param name="error">Gets every line of the error output, where some programs say how far they are.</param>
        private int Start(string exe, string args, Action<string> line, List<string> tail, Dictionary<string, string> settings, Action<string> error)
        {
            Stop();
            ProcessStartInfo si = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = _work
            };
            si.EnvironmentVariables["NLTK_DATA"] = Path.Combine(SpeechTools.Models, "nltk");
            if (settings != null) foreach (KeyValuePair<string, string> v in settings) if (v.Value.Length > 0) si.EnvironmentVariables[v.Key] = v.Value; else si.EnvironmentVariables.Remove(v.Key);
            using (Process p = new Process { StartInfo = si })
            {
                p.OutputDataReceived += (o, e) => { if (e.Data != null && line != null) line(e.Data); };
                p.ErrorDataReceived += (o, e) =>
                {
                    if (e.Data == null) return;
                    if (error != null) error(e.Data);
                    if (tail == null) return;
                    lock (tail) { tail.Add(e.Data); if (tail.Count > 60) tail.RemoveAt(0); }
                };
                lock (_lock) { Stop(); p.Start(); _process = p; }
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                lock (_lock) _process = null;
                Stop();
                return p.ExitCode;
            }
        }

        private static string Quote(string s) { return "\"" + s + "\""; }

        // ---------------------------------------------------------------- Setting up

        private void InstallConstMe()
        {
            string zip = Path.Combine(_work, "cli.zip"), dir = Path.GetDirectoryName(SpeechTools.ConstMeExe);
            Download(SpeechTools.ConstMeUrl, zip, SpeechTools.ConstMeBytes, SpeechTools.ConstMeSha256, "Downloading Const-me's Whisper");
            Directory.CreateDirectory(dir);
            using (ZipArchive a = ZipFile.OpenRead(zip))
                foreach (ZipArchiveEntry e in a.Entries.Where(x => x.Name.Length > 0))
                    e.ExtractToFile(Path.Combine(dir, e.Name), true);
        }

        private bool WhisperXWorks()
        {
            if (!File.Exists(SpeechTools.Python)) return false;
            bool ok = false;
            return Start(SpeechTools.Python, "-I -X utf8 " + Quote(HelperFile()) + " check", l => { if (l.StartsWith("whisperx ")) ok = true; }, null) == 0 && ok;
        }

        private void EnsureWhisperX()
        {
            if (SpeechTools.HasWhisperX) return;
            Say(1, "Checking WhisperX");
            if (!WhisperXWorks()) InstallWhisperX();
            SpeechTools.MarkWhisperXReady();
        }

        private void Download(string url, string path, long bytes, string sha256, string text)
        {
            // Each download fills the bar once.
            _top = 0;
            string part = path + ".part";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            DriveInfo drive = new DriveInfo(Path.GetPathRoot(path));
            if (drive.AvailableFreeSpace < bytes + 200000000) throw new SpeechException("There isn't enough free space on drive " + drive.Name + " for this download (" + SpeechTools.Size(bytes) + ").");
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
                q.UserAgent = "YTColorSubtitles";
                q.ReadWriteTimeout = 60000;
                using (SHA256 sha = SHA256.Create())
                {
                    using (WebResponse r = q.GetResponse())
                    using (Stream from = r.GetResponseStream())
                    using (FileStream to = File.Create(part))
                    {
                        byte[] buffer = new byte[1 << 17];
                        long done = 0, shown = -1;
                        int n;
                        while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            Stop();
                            to.Write(buffer, 0, n);
                            sha.TransformBlock(buffer, 0, n, null, 0);
                            done += n;
                            if (done * 200 / bytes == shown) continue;
                            shown = done * 200 / bytes;
                            Say(Math.Min(100, done * 100.0 / bytes), text + ": " + SpeechTools.Size(done) + " of " + SpeechTools.Size(bytes));
                        }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        string got = string.Concat(sha.Hash.Select(b => b.ToString("x2")));
                        if (done != bytes || got != sha256) throw new SpeechException("The download was damaged or has changed, so it was thrown away. Try again.");
                    }
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(part, path);
            }
            catch (WebException ex) { throw new SpeechException("The download didn't work. Check your internet connection.\n\n" + ex.Message); }
            finally
            {
                _top = 0;
                try { if (File.Exists(part)) File.Delete(part); }
                catch (IOException) { }
            }
        }

        // ---------------------------------------------------------------- Words

        /// <summary>Whisper describes sounds as [Music] or (applause), and marks songs with notes. Those aren't words.</summary>
        public static bool IsNoise(string text)
        {
            string t = text.Trim();
            return !t.Any(char.IsLetterOrDigit) || Regex.IsMatch(t, @"^(\[[^\]]*\]|\([^\)]*\)|\*[^\*]*\*)[\s\.]*$");
        }

        private static List<SpokenSegment> ReadSegments(Dictionary<string, object> json, List<SpokenSegment> given)
        {
            List<SpokenSegment> result = new List<SpokenSegment>();
            int n = 0;
            foreach (Dictionary<string, object> s in ((IEnumerable)json["segments"]).Cast<Dictionary<string, object>>())
            {
                SpokenSegment seg = given != null ? given[n++] : new SpokenSegment { Start = Num(s["start"]) * 1000, End = Num(s["end"]) * 1000, Text = Regex.Replace((string)s["text"], @"\s+", " ").Trim() };
                object words;
                SetWords(seg, s.TryGetValue("words", out words) ? ((IEnumerable)words).Cast<Dictionary<string, object>>().ToList() : null);
                result.Add(seg);
            }
            return result;
        }

        private static double Num(object o) { return Convert.ToDouble(o, Util.Inv); }

        /// <summary>
        /// Gives every word of the text its time. WhisperX may cut words differently than this app does, so they are matched letter by letter.
        /// Words without a time (numbers, mostly) share the room between their neighbors.
        /// </summary>
        private static void SetWords(SpokenSegment seg, List<Dictionary<string, object>> aligned)
        {
            List<Match> found = RichLine.WordMatches(seg.Text);
            seg.Words = found.Select(m => new SpokenWord { Text = m.Value, Start = -1, Space = m.Index + m.Length < seg.Text.Length && char.IsWhiteSpace(seg.Text[m.Index + m.Length]) }).ToList();
            seg.Timed = false;
            if (aligned != null)
            {
                List<double[]> letters = new List<double[]>();
                object score;
                foreach (Dictionary<string, object> w in aligned)
                {
                    double[] t = w.ContainsKey("start") && w.ContainsKey("end") ? new[] { Num(w["start"]) * 1000, Num(w["end"]) * 1000, w.TryGetValue("score", out score) ? Num(score) : -1 } : null;
                    letters.AddRange(((string)w["word"]).Where(c => !char.IsWhiteSpace(c)).Select(c => t));
                }
                if (letters.Count == seg.Words.Sum(w => w.Text.Length))
                {
                    int at = 0;
                    foreach (SpokenWord w in seg.Words)
                    {
                        List<double[]> own = letters.GetRange(at, w.Text.Length).Where(t => t != null).ToList();
                        at += w.Text.Length;
                        if (own.Count == 0) continue;
                        w.Start = own.Min(t => t[0]);
                        w.End = own.Max(t => t[1]);
                        w.Score = own.Average(t => t[2]);
                        seg.Timed = true;
                    }
                }
            }
            // Fill the holes.
            for (int i = 0; i < seg.Words.Count; i++)
            {
                if (seg.Words[i].Start >= 0) continue;
                int j = i;
                while (j < seg.Words.Count && seg.Words[j].Start < 0) j++;
                double from = i > 0 ? seg.Words[i - 1].End : seg.Start, to = j < seg.Words.Count ? seg.Words[j].Start : seg.End;
                if (to < from + (j - i) * 10) to = from + (j - i) * 10;
                double total = seg.Words.Skip(i).Take(j - i).Sum(w => w.Text.Length + 2), sum = 0;
                for (; i < j; i++)
                {
                    seg.Words[i].Start = from + (to - from) * sum / total;
                    sum += seg.Words[i].Text.Length + 2;
                    seg.Words[i].End = from + (to - from) * sum / total;
                }
            }
            for (int i = 1; i < seg.Words.Count; i++)
            {
                seg.Words[i].Start = Math.Max(seg.Words[i].Start, seg.Words[i - 1].End);
                seg.Words[i].End = Math.Max(seg.Words[i].End, seg.Words[i].Start + 10);
            }
        }

        // ---------------------------------------------------------------- Lines

        /// <summary>Cuts the speech into subtitles, preferring the ends of sentences, commas and pauses, and avoiding lonely last words.</summary>
        public static List<SpokenLine> MakeLines(List<SpokenSegment> segments, int maxChars, int stayMs = 250, bool rows = true)
        {
            List<SpokenLine> lines = new List<SpokenLine>();
            foreach (SpokenSegment seg in segments)
            {
                List<SpokenWord> w = seg.Words;
                int n = w.Count;
                if (n == 0) continue;
                double[] best = new double[n + 1];
                int[] from = new int[n + 1];
                for (int j = 1; j <= n; j++)
                {
                    best[j] = double.MaxValue;
                    int len = 0;
                    double inside = 0;
                    for (int i = j - 1; i >= 0; i--)
                    {
                        len += w[i].Text.Length + (i < j - 1 && w[i].Space ? 1 : 0);
                        if (len > maxChars && i < j - 1) break;
                        if (i < j - 1)
                        {
                            if (w[i + 1].Start - w[i].End > 700) inside += 60;
                            if (Regex.IsMatch(w[i].Text, @"[\.\?!\u2026\u3002\uFF1F\uFF01][""'\u201D\u2019\)]*$")) inside += 14;
                        }
                        double empty = 1 - Math.Min(1, len / (double)maxChars), cost = 15 + 60 * empty * empty + inside;
                        if (j < n)
                        {
                            if (Regex.IsMatch(w[j - 1].Text, @"[\.\?!\u2026\u3002\uFF1F\uFF01][""'\u201D\u2019\)]*$")) cost -= 22;
                            else if (Regex.IsMatch(w[j - 1].Text, @"[,;:\u2014\u3001\uFF0C]$")) cost -= 12;
                            if (w[j].Start - w[j - 1].End > 250) cost -= 14;
                        }
                        if (best[i] + cost < best[j]) { best[j] = best[i] + cost; from[j] = i; }
                    }
                }
                List<int> cuts = new List<int>();
                for (int j = n; j > 0; j = from[j]) cuts.Add(j);
                cuts.Reverse();
                int a = 0;
                foreach (int b in cuts)
                {
                    List<SpokenWord> part = w.GetRange(a, b - a);
                    a = b;
                    long start = (long)Math.Max(0, part[0].Start - 120) / 10 * 10, end = ((long)part[part.Count - 1].End + stayMs) / 10 * 10;
                    // Different people can be on screen at the same time, each in their own row. One person has one line at a time.
                    // Without rows for people, there is only one line at a time.
                    SpokenLine before = lines.LastOrDefault(x => x.Who == seg.Who || !rows);
                    if (before != null)
                    {
                        start = Math.Max(start, Math.Min((long)part[0].Start / 10 * 10, before.End));
                        // Tiny gaps look like flicker, and lines must not overlap.
                        if (start - before.End < 300) before.End = Math.Max(before.Start + 100, start);
                        start = Math.Max(start, before.End);
                    }
                    // There are three rows, so a fourth line sends the oldest one away.
                    List<SpokenLine> open = seg.Who < 0 || !rows ? new List<SpokenLine>() : lines.Skip(lines.Count - 12).Where(x => x != before && x.End > start).OrderBy(x => x.End).ToList();
                    for (int i = 0; i < open.Count - 2; i++) open[i].End = Math.Max(open[i].Start + 100, start);
                    SpokenLine line = new SpokenLine { From = seg, Who = seg.Who, Start = start, End = Math.Max(end, start + 300), Text = Rows(part, maxChars) };
                    List<SpokenWord> real = part.Where(x => x.Text.Any(char.IsLetterOrDigit)).ToList();
                    line.Unsure = Enumerable.Range(0, real.Count).Where(i => real[i].Unsure).ToList();
                    foreach (int i in line.Unsure.Where(i => real[i].Choices != null)) line.Choices[i] = real[i].Choices;
                    if (seg.Timed) line.Words = part.Select(x => new WordTime((int)Math.Round((x.Start - start) / 10), (int)Math.Round((x.End - start) / 10))).ToList();
                    lines.Add(line);
                }
            }
            return lines;
        }

        /// <summary>Nobody can read a line that blinks, so a very short one is joined with the line right after or before it.</summary>
        /// <param name="may">Says which lines may be joined, or null for all of them.</param>
        public static List<SpokenLine> JoinShort(List<SpokenLine> lines, int maxChars, Func<SpokenLine, SpokenLine, bool> may = null)
        {
            const int Short = 750, Near = 300;
            List<SpokenLine> all = lines.OrderBy(l => l.Start).ToList();
            Func<int, bool> fits = i => i >= 0 && i + 1 < all.Count && all[i + 1].Start - all[i].End < Near && all[i].Text.Length + 1 + all[i + 1].Text.Length <= maxChars && (all[i].Words == null) == (all[i + 1].Words == null) && (may == null || may(all[i], all[i + 1]));
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].End - all[i].Start >= Short) continue;
                bool next = fits(i), before = fits(i - 1);
                if (!next && !before) continue;
                // With the shorter one of its neighbors.
                int a = next && (!before || all[i + 1].Text.Length <= all[i - 1].Text.Length) ? i : i - 1;
                SpokenLine x = all[a], y = all[a + 1];
                int later = (int)((y.Start - x.Start) / 10);
                if (x.Words != null) x.Words.AddRange(y.Words.Select(w => new WordTime(w.Start + later, w.End + later)));
                int realWords = RichLine.WordMatches(x.Text).Count(w => w.Value.Any(char.IsLetterOrDigit));
                foreach (KeyValuePair<int, List<Choice>> c in y.Choices) x.Choices[c.Key + realWords] = c.Value;
                if (y.Unsure != null) x.Unsure = (x.Unsure ?? new List<int>()).Concat(y.Unsure.Select(u => u + realWords)).ToList();
                x.Text += " " + y.Text;
                x.End = y.End;
                all.RemoveAt(a + 1);
                // It can still be short.
                i = a - 1;
            }
            return all;
        }

        private static string Rows(List<SpokenWord> part, int maxChars)
        {
            string text = string.Concat(part.Select((w, i) => w.Text + (w.Space && i < part.Count - 1 ? " " : "")));
            if (maxChars <= 60 || text.Length <= 44) return text;
            // Two rows of about the same length.
            int middle = Enumerable.Range(0, text.Length).Where(i => text[i] == ' ').DefaultIfEmpty(-1).OrderBy(i => Math.Abs(i - text.Length / 2)).First();
            return middle < 0 ? text : text.Substring(0, middle) + "\n" + text.Substring(middle + 1);
        }
    }
}
