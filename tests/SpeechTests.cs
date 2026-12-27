using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;

namespace YTColorSubtitles
{
    /// <summary>
    /// Runs the real speech engines through the finished app: SpeechTests.exe folder.
    /// The folder needs speech.mp4, speech.tsv (start in ms, tab, word) and silent.mp4.
    /// </summary>
    public static class SpeechTests
    {
        static int passed, failed;

        static void Check(string name, bool ok, string detail = "")
        {
            if (ok) passed++; else failed++;
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + name + (ok ? "" : "  " + detail));
        }

        static string Plain(string w) { return Regex.Replace(w.ToLowerInvariant(), @"[^\w]", ""); }

        [STAThread]
        public static int Main(string[] args)
        {
            Program.EnableEmbeddedConverter();
            return args.Length > 1 ? Long(args[0], args[1]) : Run(args[0]);
        }

        /// <summary>SpeechTests.exe folder long.mp4: speech.mp4 repeated many times, to see how long a real video takes.</summary>
        static int Long(string dir, string video)
        {
            string[] one = File.ReadAllLines(Path.Combine(dir, "speech.tsv")).Select(l => l.Split('\t')).OrderBy(p => double.Parse(p[0], Util.Inv)).Select(p => Plain(p[1])).ToArray();
            SpeechResult r = Go("Long video", new SpeechOptions { Media = video, Engine = SpeechEngine.Both, Language = "", Model = SpeechTools.AllModels.First(m => m.Name == "small") });
            List<SpokenLine> lines = SpeechJob.MakeLines(r.Segments, 24);
            List<string> heard = r.Segments.SelectMany(s => s.Words).Select(w => Plain(w.Text)).ToList();
            int right = 0, at = 0;
            foreach (string w in heard) { int i = Array.IndexOf(one, w, at); if (i < 0) i = Array.IndexOf(one, w); if (i >= 0) { right++; at = (i + 1) % one.Length; } }
            Console.WriteLine("  " + heard.Count + " words heard, " + right + " of them known, " + lines.Count + " lines, last ends at " + Util.Time(lines.Last().End));
            Check("Long video: lines are in order without overlap", lines.Zip(lines.Skip(1), (a, b) => a.End <= b.Start).All(x => x));
            Check("Long video: every line has word times", lines.All(l => l.Words != null && l.Words.Count == RichLine.WordMatches(l.Text).Count));
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            foreach (SpokenLine l in lines)
            {
                RichLine x = new RichLine { Words = l.Words, Karaoke = KaraokeMode.CurrentWord };
                x.Runs.Add(new RunFmt { T = l.Text });
                x.TidyWords();
                d.Add(l.Start, l.End, "Default", x.ToAss(d.FindStyle("Default"), l.End - l.Start));
            }
            foreach (KaraokeMode mode in new[] { KaraokeMode.Highlight, KaraokeMode.CurrentWord, KaraokeMode.SmoothFade, KaraokeMode.PopWord })
            {
                foreach (SubLine l in d.Lines) { RichLine x = RichLine.Parse(l.Text, l.StyleObject, l.Duration); x.Karaoke = mode; l.Text = x.ToAss(l.StyleObject, l.Duration); }
                Stopwatch sw = Stopwatch.StartNew();
                string ytt = Path.Combine(dir, "long.ytt");
                YouTubeConverter.Export(YouTubeConverter.Prepare(d, d.Lines), ytt);
                Console.WriteLine("  " + mode + ": " + new FileInfo(ytt).Length / 1024 + " KB for YouTube, made in " + sw.ElapsedMilliseconds + " ms");
                File.Delete(ytt);
            }
            Console.WriteLine("passed " + passed + ", failed " + failed);
            return failed == 0 ? 0 : 1;
        }

        static List<KeyValuePair<double, string>> truth;

        static SpeechResult Go(string name, SpeechOptions o)
        {
            List<string> steps = new List<string>();
            double last = 0;
            bool backwards = false;
            SpeechJob job = new SpeechJob();
            job.Progress = (p, text) => { lock (steps) { if (steps.LastOrDefault() != text) steps.Add(text); if (text.StartsWith("Downloading")) last = 0; else if (p >= 0) { if (p < last - 1) backwards = true; last = p; } /* each download fills the bar once */ } };
            Stopwatch sw = Stopwatch.StartNew();
            SpeechResult r = job.Run(o);
            Console.WriteLine("\n" + name + ": " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s, language " + r.Language + (r.Note.Length > 0 ? ", note: " + r.Note : ""));
            Console.WriteLine("  steps: " + string.Join(" > ", steps));
            Check(name + ": the progress bar only moves forward", !backwards);
            Check(name + ": ffmpeg is used exactly when it is there", steps.Any(s => s.EndsWith("without ffmpeg")) == (SpeechTools.FindOnPath("ffmpeg.exe") == null));
            return r;
        }

        static void Compare(string name, SpeechResult r, double limit)
        {
            List<SpokenWord> words = r.Segments.SelectMany(s => s.Words).ToList();
            string heard = string.Join(" ", words.Select(w => Plain(w.Text))), said = string.Join(" ", truth.Select(t => Plain(t.Value)));
            Check(name + ": all " + truth.Count + " words are right", heard == said, "\n  said  " + said + "\n  heard " + heard);
            if (words.Count != truth.Count) return;
            double[] off = words.Zip(truth, (w, t) => Math.Abs(w.Start - t.Key)).OrderBy(x => x).ToArray();
            Console.WriteLine("  word starts are off by " + off[off.Length / 2].ToString("0") + " ms (typical), " + off.Last().ToString("0") + " ms (worst)");
            if (limit > 0) Check(name + ": word times are measured", r.Segments.All(s => s.Timed) && off.Last() < limit);
        }

        static int LeftOver()
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE Name='python.exe' OR Name='main.exe'"))
                return s.Get().Cast<ManagementObject>().Count(p => ((string)p["CommandLine"] ?? "").Contains(".ytcolorsubtitles"));
        }

        static int Run(string dir)
        {
            string video = Path.Combine(dir, "Pr\u00F8ve video \u00F8.mp4");
            File.Copy(Path.Combine(dir, "speech.mp4"), video, true);
            truth = File.ReadAllLines(Path.Combine(dir, "speech.tsv")).Select(l => l.Split('\t')).Select(p => new KeyValuePair<double, string>(double.Parse(p[0], Util.Inv), p[1])).OrderBy(p => p.Key).ToList();
            string[] before = Directory.GetFiles(dir);
            SpeechModel small = SpeechTools.AllModels.First(m => m.Name == "small");
            Func<SpeechEngine, string, SpeechOptions> opt = (e, lang) => new SpeechOptions { Media = video, Engine = e, Language = lang, Model = small };

            SpeechResult both = Go("Both", opt(SpeechEngine.Both, ""));
            Check("Both: finds out the language", both.Language == "en", both.Language);
            Compare("Both", both, 200);
            foreach (SpokenLine l in SpeechJob.MakeLines(both.Segments, 24)) Console.WriteLine("    " + Util.Time(l.Start) + "  " + l.Text);

            Compare("WhisperX only", Go("WhisperX only", opt(SpeechEngine.WhisperX, "")), 200);
            SpeechResult quick = Go("Const-me only", opt(SpeechEngine.ConstMe, "en"));
            Compare("Const-me only", quick, 0);
            Check("Const-me only: says its word times are estimates", quick.Segments.All(s => !s.Timed) && SpeechJob.MakeLines(quick.Segments, 24).All(l => l.Words == null));

            // A real person instead of a computer voice, if there is a jfk.wav.
            SpeechOptions person = opt(SpeechEngine.Both, "");
            person.Media = Path.Combine(dir, "jfk.wav");
            if (File.Exists(person.Media))
            {
                SpeechResult r = Go("Real recording", person);
                List<SpokenLine> lines = SpeechJob.MakeLines(r.Segments, 24);
                foreach (SpokenLine l in lines) Console.WriteLine("    " + Util.Time(l.Start) + " - " + Util.Time(l.End) + "  " + l.Text);
                Check("Real recording: right words", Regex.Replace(string.Join(" ", lines.Select(l => l.Text)).ToLowerInvariant(), @"[^\w ]", "") == "and so my fellow americans ask not what your country can do for you ask what you can do for your country", string.Join(" / ", lines.Select(l => l.Text)));
                Check("Real recording: every word is timed", r.Segments.All(s => s.Timed));
            }

            // The user's own lines, with rough times.
            SpeechOptions match = opt(SpeechEngine.Both, "en");
            match.Match = new List<SpokenSegment>();
            for (int i = 0; i < truth.Count; i += 6)
                match.Match.Add(new SpokenSegment { Start = Math.Max(0, truth[i].Key - 400), End = truth[Math.Min(truth.Count - 1, i + 5)].Key + 900, Text = string.Join(" ", truth.Skip(i).Take(6).Select(t => t.Value)) });
            Compare("Time my subtitles", Go("Time my subtitles", match), 250);

            // Without ffmpeg.
            string path = Environment.GetEnvironmentVariable("PATH");
            Environment.SetEnvironmentVariable("PATH", string.Join(";", path.Split(';').Where(p => p.Length > 0 && !File.Exists(Path.Combine(p.Trim('"'), "ffmpeg.exe")))));
            Check("ffmpeg is hidden for this test", SpeechTools.FindOnPath("ffmpeg.exe") == null);
            Compare("Without ffmpeg", Go("Without ffmpeg", opt(SpeechEngine.Both, "en")), 200);

            // late.mp4 is the same video with the sound starting 1.5 s later.
            List<KeyValuePair<double, string>> normal = truth;
            truth = normal.Select(t => new KeyValuePair<double, string>(t.Key + 1500, t.Value)).ToList();
            SpeechOptions late = opt(SpeechEngine.Both, "en");
            late.Media = Path.Combine(dir, "late.mp4");
            Compare("Late sound, without ffmpeg", Go("Late sound, without ffmpeg", late), 250);
            Environment.SetEnvironmentVariable("PATH", path);
            Compare("Late sound, with ffmpeg", Go("Late sound, with ffmpeg", late), 250);
            truth = normal;

            // Things that must fail with a clear message.
            Func<SpeechOptions, string> error = o => { try { new SpeechJob().Run(o); return "no error"; } catch (SpeechException ex) { return ex.Message; } };
            string e1 = error(opt(SpeechEngine.ConstMe, ""));
            Check("Const-me without a language explains itself", e1.Contains("language"), e1);
            SpeechOptions silent = opt(SpeechEngine.Both, "en");
            silent.Media = Path.Combine(dir, "silent.mp4");
            string e2 = error(silent);
            Console.WriteLine("  a video without sound says: " + e2);
            Check("a video without sound explains itself", e2.Contains("sound"), e2);

            // A fresh PC: Const-me's program and a speech model are downloaded, checked and used.
            string constMe = Path.GetDirectoryName(SpeechTools.ConstMeExe), aside = constMe + "-aside";
            SpeechModel tiny = new SpeechModel { Name = "tiny", Label = "Test", Bytes = 77691713, Sha256 = "be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21" };
            Directory.Move(constMe, aside);
            try
            {
                SpeechOptions fresh = opt(SpeechEngine.ConstMe, "en");
                fresh.Model = tiny;
                Check("Fresh PC: both downloads are announced", SpeechTools.Missing(fresh).Count == 2, string.Join("; ", SpeechTools.Missing(fresh)));
                SpeechResult r = Go("Fresh PC", fresh);
                Check("Fresh PC: it works after the downloads", r.Segments.Sum(s => s.Words.Count) > 40 && tiny.IsHere && SpeechTools.HasConstMe);
                File.Delete(tiny.File);
                tiny.Sha256 = tiny.Sha256.Replace('b', 'c');
                string e3 = error(fresh);
                Check("a damaged download is refused and removed", e3.Contains("damaged") && !File.Exists(tiny.File) && !File.Exists(tiny.File + ".part"), e3);
            }
            finally
            {
                if (File.Exists(tiny.File)) File.Delete(tiny.File);
                if (Directory.Exists(constMe)) Directory.Delete(constMe, true);
                Directory.Move(aside, constMe);
            }

            // Cancel in the middle.
            foreach (int wait in new[] { 300, 2500, 7000 })
            {
                SpeechJob job = new SpeechJob();
                bool stopped = false;
                Exception other = null;
                Thread t = new Thread(() => { try { job.Run(opt(SpeechEngine.WhisperX, "en")); } catch (OperationCanceledException) { stopped = true; } catch (Exception ex) { other = ex; } });
                t.Start();
                Thread.Sleep(wait);
                Stopwatch sw = Stopwatch.StartNew();
                job.Cancel();
                t.Join(8000);
                Thread.Sleep(500);
                Check("cancel after " + wait + " ms stops everything", stopped && LeftOver() == 0, "stopped " + stopped + ", left over " + LeftOver() + ", took " + sw.ElapsedMilliseconds + " ms " + other);
            }

            Check("nothing is written next to the video", before.SequenceEqual(Directory.GetFiles(dir)));
            string work = Path.Combine(SpeechTools.Root, "work");
            Check("no temporary files stay behind", !Directory.Exists(work) || !Directory.EnumerateFileSystemEntries(work).Any());
            Console.WriteLine("\npassed " + passed + ", failed " + failed);
            return failed == 0 ? 0 : 1;
        }
    }
}
