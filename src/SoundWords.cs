using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>A word for something you hear, like "door slams". In a subtitle it stands in brackets.</summary>
    public class SoundWord
    {
        public string Group, Text;
        /// <summary>The kinds of sound it stands for, as numbers of the AudioSet list. Empty for words nobody can listen for.</summary>
        public int[] Kinds;
        /// <summary>True for sounds that go on, like rain. They are written once, when they begin.</summary>
        public bool Lasts;
        /// <summary>More than 1 for sounds that are easily heard by mistake.</summary>
        public double Harder = 1;
    }

    /// <summary>A sound that was heard in the video, in ms.</summary>
    public class HeardSound
    {
        public SoundWord Word;
        public long Start, End;
        public double Score;
    }

    public static class SoundWords
    {
        public const string StyleName = "Sound words";
        private const string People = "People", Animals = "Animals", Home = "At home", Crash = "Crashes and fights", Road = "On the road", Nature = "Weather and nature", Music = "Music";

        public static readonly SoundWord[] All = new[]
        {
            Make(People, "laughs", 16, 17, 18, 19, 20, 21), Make(People, "sighs", 26), Make(People, "gasps", 44), Make(People, "screams", 14), Make(People, "cries", 22, 24), Make(People, "baby cries", 23),
            Make(People, "coughs", 47), Make(People, "sneezes", 49), Make(People, "sniffs", 50), Make(People, "clears throat", 48), Make(People, "groans", 25, 38, 39), Make(People, "snores", 43), Make(People, "pants", 45),
            Make(People, "burps", 58), Make(People, "hiccups", 59), Make(People, "whistles", 40), Make(People, "applause", 63, 67), Make(People, "cheering", 66), Make(People, "footsteps", 53, 51),
            Make(People, "whispers"), Make(People, "chuckles"), Make(People, "gulps"), Make(People, "crowd talking"),

            Make(Animals, "dog barks", 74, 75, 76, 78), Make(Animals, "cat meows", 81, 83, 85), Make(Animals, "birds chirp", 111, 112, 113).Long(), Make(Animals, "wolf howls", 77), Make(Animals, "growls", 79), Make(Animals, "roars", 109, 110),
            Make(Animals, "crow caws", 117, 118), Make(Animals, "owl hoots", 119, 120).Hard(1.6), Make(Animals, "horse neighs", 89), Make(Animals, "hooves clop", 88).Hard(1.3), Make(Animals, "cow moos", 90, 91), Make(Animals, "pig oinks", 93, 94).Hard(1.4),
            Make(Animals, "sheep bleats", 95, 96, 97), Make(Animals, "rooster crows", 99, 101), Make(Animals, "duck quacks", 104, 105), Make(Animals, "frog croaks", 132, 133), Make(Animals, "bees buzz", 129, 130, 131), Make(Animals, "crickets chirp", 127).Long(),

            Make(Home, "door slams", 358), Make(Home, "door closes", 354, 357).Hard(1.3), Make(Home, "door creaks", 486), Make(Home, "knocking", 359), Make(Home, "doorbell rings", 355, 356), Make(Home, "phone rings", 389, 390, 391),
            Make(Home, "alarm rings", 388, 395, 399, 400), Make(Home, "clock ticks", 406, 407, 408).Long(), Make(Home, "typing", 384, 385, 386).Long(), Make(Home, "keys jingle", 379), Make(Home, "dishes clatter", 364, 365), Make(Home, "water runs", 370, 371),
            Make(Home, "toilet flushes", 374), Make(Home, "vacuum cleaner hums", 377).Long(), Make(Home, "camera clicks", 416, 417), Make(Home, "beeping", 481), Make(Home, "phone buzzes"), Make(Home, "door opens"),

            Make(Crash, "glass breaks", 441, 443, 470), Make(Crash, "glass clinks", 442), Make(Crash, "crash", 469), Make(Crash, "explosion", 426, 435), Make(Crash, "gunshots", 427, 428, 429).Hard(1.2), Make(Crash, "fireworks", 432, 433),
            Make(Crash, "thud", 460, 461), Make(Crash, "bang", 466), Make(Crash, "smack", 467, 468), Make(Crash, "whoosh", 459), Make(Crash, "splash", 445), Make(Crash, "pop", 434), Make(Crash, "sword clashes"), Make(Crash, "electricity crackles"),

            Make(Road, "car horn honks", 308, 309, 318), Make(Road, "engine starts", 351), Make(Road, "engine revs", 353), Make(Road, "tires squeal", 312, 313), Make(Road, "siren wails", 396, 397, 322, 323, 324, 325), Make(Road, "train passes", 329, 330, 331, 332),
            Make(Road, "motorcycle drives", 326), Make(Road, "helicopter flies", 339), Make(Road, "plane flies", 335, 340), Make(Road, "car door closes"),

            Make(Nature, "thunder", 286, 287), Make(Nature, "rain falls", 289, 290, 291).Long(), Make(Nature, "wind blows", 283).Long(), Make(Nature, "fire crackles", 298, 299).Long(), Make(Nature, "waves crash", 294, 295).Long(), Make(Nature, "leaves rustle", 284),

            Make(Music, "music playing", 137).Long().Hard(1.8), Make(Music, "dramatic music"), Make(Music, "scary music"), Make(Music, "happy music"), Make(Music, "sad music"), Make(Music, "soft music"), Make(Music, "music stops"), Make(Music, "singing"), Make(Music, "silence")
        };

        private static SoundWord Make(string group, string text, params int[] kinds) { return new SoundWord { Group = group, Text = text, Kinds = kinds }; }
        private static SoundWord Long(this SoundWord w) { w.Lasts = true; return w; }
        private static SoundWord Hard(this SoundWord w, double times) { w.Harder = times; return w; }

        public static string[] Groups { get { return All.Select(w => w.Group).Distinct().ToArray(); } }

        /// <summary>The words as they stand in a subtitle: in brackets, and only once.</summary>
        public static string InBrackets(string words)
        {
            string s = Regex.Replace(Util.SafeText(words ?? ""), @"[\[\]\s]+", " ").Trim();
            return s.Length == 0 ? "" : "[" + s + "]";
        }

        /// <summary>The look of sound words: a bit smaller, gray and leaning, at the top so they never cover what somebody says.</summary>
        public static SubStyle StyleFor(SubDoc doc)
        {
            SubStyle st = doc.Styles.FirstOrDefault(s => s.Name == StyleName);
            if (st != null) return st;
            st = new SubStyle { Name = StyleName, Primary = Color.FromRgb(0xD5, 0xDC, 0xE6), Italic = true, Size = Math.Round(doc.BaseStyle.Size * 0.9, 2), Alignment = 8, Auto = true };
            st.SetLook(EdgeType.None, Colors.Black, true, SubStyle.DefaultBox);
            doc.Styles.Add(st);
            return st;
        }

        /// <summary>Makes the subtitle for a sound. It isn't sorted into the list yet.</summary>
        public static SubLine Add(SubDoc doc, string words, long start, long length, bool top)
        {
            SubStyle st = StyleFor(doc);
            return doc.Add(start, start + length, st.Name, (top == (st.Alignment >= 7) ? "" : top ? "{\\an8}" : "{\\an2}") + InBrackets(words));
        }

        /// <summary>Writes down everything that was heard, except what is there already. Returns the new subtitles.</summary>
        public static List<SubLine> AddAll(SubDoc doc, IEnumerable<HeardSound> heard, bool top)
        {
            List<SubLine> added = new List<SubLine>();
            List<SubLine> old = doc.Lines.Where(l => Util.StripTags(l.Text).TrimStart().StartsWith("[")).ToList();
            foreach (HeardSound h in heard.OrderBy(x => x.Start))
            {
                string text = InBrackets(h.Word.Text);
                if (old.Any(l => Util.StripTags(l.Text).Trim() == text && l.Start < h.End + 1500 && l.End > h.Start - 1500)) continue;
                long start = Math.Max(0, h.Start - 80) / 10 * 10, length = h.Word.Lasts ? 3000 : Math.Max(1200, Math.Min(2500, (h.End - h.Start) / 10 * 10));
                // Two sounds right after each other take turns.
                SubLine before = added.LastOrDefault();
                if (before != null && before.End > start) before.End = Math.Max(before.Start + 500, start);
                added.Add(Add(doc, h.Word.Text, start, length, top));
            }
            return added;
        }
    }

    public partial class SpeechJob
    {
        // Knows 527 kinds of sound: CED-small by Heinrich Dinkel and others (Apache 2.0), in the form of the sherpa-onnx project.
        public static readonly string SoundsFile = Path.Combine(SpeechTools.Models, "sounds-ced-small.onnx");
        private const string SoundsUrl = "https://huggingface.co/k2-fsa/sherpa-onnx-ced-small-audio-tagging-2024-04-19/resolve/afbf166bdf847d68f2adfe0c358be20d704c2289/model.int8.onnx";
        private const long SoundsBytes = 22626947;
        private const string SoundsSha256 = "ccb9f661014c047e5878a140eda1d816b5579a9ac32a196f062240872e32f489";
        private static bool HasSounds { get { FileInfo f = new FileInfo(SoundsFile); return f.Exists && f.Length == SoundsBytes; } }

        /// <summary>What still has to be downloaded to listen for sounds.</summary>
        public static List<string> MissingForSounds()
        {
            List<string> list = new List<string>();
            if (!HasSounds) list.Add("the sound model (" + SpeechTools.Size(SoundsBytes) + ")");
            if (!SpeechTools.HasWhisperX && !File.Exists(SpeechTools.Python)) list.Add(NewPc.Name);
            return list;
        }

        /// <summary>Listens to a whole video. "least" is how sure it has to be, from 0 to 1. Blocks, so it belongs on a background thread.</summary>
        public List<HeardSound> Listen(string media, IEnumerable<SoundWord> words, double least)
        {
            if (!File.Exists(media)) throw new SpeechException("The video or sound file isn't there anymore: " + media);
            return InWork(() =>
            {
                EnsureWhisperX();
                if (!HasSounds) Download(SoundsUrl, SoundsFile, SoundsBytes, SoundsSha256, "Downloading the sound model");
                string wav = MakeWav(media, true), job = Path.Combine(_work, "sounds.json"), answer = Path.Combine(_work, "sounds-result.json");
                List<SoundWord> want = words.Where(w => w.Kinds.Length > 0).ToList();
                File.WriteAllText(job, _json.Serialize(new Dictionary<string, object>
                {
                    { "audio", wav }, { "out", answer }, { "models", SpeechTools.Models }, { "sounds", SoundsFile }, { "least", least },
                    { "words", want.ToDictionary(w => w.Text, w => (object)w.Kinds) }, { "long", want.Where(w => w.Lasts).Select(w => w.Text).ToList() },
                    { "harder", want.Where(w => w.Harder != 1).ToDictionary(w => w.Text, w => (object)w.Harder) }
                }), new UTF8Encoding(false));
                Dictionary<string, object> result = Ask("sounds", job, answer, 8, 99);
                return ((IEnumerable)result["found"]).Cast<Dictionary<string, object>>().Select(f => new HeardSound
                {
                    Word = want.First(w => w.Text == (string)f["word"]), Start = (long)(Num(f["start"]) * 1000), End = (long)(Num(f["end"]) * 1000), Score = Num(f["score"])
                }).ToList();
            });
        }

        /// <summary>What is going on in a video besides the words: sounds, parts where somebody sings, and how sure it is that each piece is shouted.</summary>
        private void HearScene(string wav, string voice, SpeechResult r, SpeechOptions o, double from, double to)
        {
            if (!HasSounds) Download(SoundsUrl, SoundsFile, SoundsBytes, SoundsSha256, "Downloading the sound model");
            string job = Path.Combine(_work, "scene.json"), answer = Path.Combine(_work, "scene-result.json");
            List<SoundWord> want = SoundWords.All.Where(w => w.Kinds.Length > 0 && w.Group != "Music").ToList();
            File.WriteAllText(job, _json.Serialize(new Dictionary<string, object>
            {
                { "audio", wav }, { "voice", voice }, { "out", answer }, { "models", SpeechTools.Models }, { "sounds", SoundsFile }, { "least", 0.4 },
                { "words", want.ToDictionary(w => w.Text, w => (object)w.Kinds) }, { "long", want.Where(w => w.Lasts).Select(w => w.Text).ToList() },
                { "harder", want.Where(w => w.Harder != 1).ToDictionary(w => w.Text, w => (object)w.Harder) },
                { "segments", r.Segments.Select(s => new Dictionary<string, object> { { "start", s.Start / 1000 }, { "end", s.End / 1000 }, { "words", s.Words.Select(w => new Dictionary<string, object> { { "start", w.Start / 1000 }, { "end", w.End / 1000 }, { "score", s.Timed ? w.Score : -1 } }).ToList() } }).ToList() }
            }), new UTF8Encoding(false));
            Dictionary<string, object> result = Ask("sounds", job, answer, from, to);
            r.Sounds = ((IEnumerable)result["found"]).Cast<Dictionary<string, object>>().Select(f => new HeardSound
            {
                Word = want.First(w => w.Text == (string)f["word"]), Start = (long)(Num(f["start"]) * 1000), End = (long)(Num(f["end"]) * 1000), Score = Num(f["score"])
            }).ToList();
            bool[] songs = ((IEnumerable)result["songs"]).Cast<bool>().ToArray();
            double[] shouts = ((IEnumerable)result["shouts"]).Cast<object>().Select(Num).ToArray();
            bool[] whispers = ((IEnumerable)result["whispers"]).Cast<bool>().ToArray();
            IEnumerable[] held = ((IEnumerable)result["held"]).Cast<IEnumerable>().ToArray();
            for (int i = 0; i < r.Segments.Count; i++)
            {
                SpokenSegment s = r.Segments[i];
                s.Whisper = i < whispers.Length && whispers[i];
                if (i < held.Length)
                    foreach (IEnumerable h in held[i])
                    {
                        double[] x = h.Cast<object>().Select(Num).ToArray();
                        s.Words[(int)x[0]].Held = x[1];
                    }
                s.Sung = i < songs.Length && songs[i];
                // Singing is loud too, but nobody shouts there.
                s.Shout = s.Sung || i >= shouts.Length ? 0 : shouts[i];
            }
        }

        /// <summary>Runs the helper and shows its progress as a part of the whole bar.</summary>
        private Dictionary<string, object> Ask(string command, string job, string answer, double from, double to)
        {
            string error = null;
            int code = Start(SpeechTools.Python, "-I -X utf8 " + Quote(HelperFile()) + " " + command + " " + Quote(job), l =>
            {
                Match m = Regex.Match(l, @"^@@(-?\d+) (.*)$");
                if (m.Success)
                {
                    int done = Util.ParseInt(m.Groups[1].Value, -1);
                    Say(done < 0 ? -1 : from + (to - from) * done / 100.0, m.Groups[2].Value.Replace("Starting WhisperX", "Getting ready to listen"));
                }
                else if (l.StartsWith("@@! ")) error = l.Substring(4);
            }, null);
            Stop();
            if (code != 0 || !File.Exists(answer)) throw new SpeechException("It stopped. " + (error ?? "Code " + code));
            return (Dictionary<string, object>)_json.DeserializeObject(File.ReadAllText(answer, Encoding.UTF8));
        }
    }
}
