using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace YTColorSubtitles
{
    /// <summary>The kinds of video and sound this app opens.</summary>
    public static class MediaFiles
    {
        public static readonly string[] Video =
        {
            ".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".flv", ".f4v", ".ts", ".mts", ".m2ts", ".mpg", ".mpeg", ".vob", ".ogv", ".3gp", ".3g2", ".asf", ".mxf", ".divx", ".gif"
        };
        public static readonly string[] Audio =
        {
            ".mp3", ".m4a", ".wav", ".flac", ".ogg", ".oga", ".opus", ".aac", ".wma", ".aiff", ".aif", ".mka", ".m4b", ".ac3", ".amr", ".caf", ".weba"
        };

        public static bool IsMedia(string ext) { return Video.Contains(ext) || Audio.Contains(ext); }

        /// <summary>For the window that chooses a file.</summary>
        public static readonly string Filter = "Video and audio|" + string.Join(";", Video.Concat(Audio).Select(e => "*" + e)) + "|All files|*.*";
    }

    /// <summary>
    /// Remembers which video belongs to which subtitle file, and where in it the user was.
    /// It is a small text file with one line for each subtitle file: the file, its video and the position in ms, with tabs between them.
    /// </summary>
    public static class VideoMemory
    {
        // Not a constant, so the tests have a memory of their own.
        public static string FileName = Path.Combine(SpeechTools.Root, "videos.txt");
        private const int Keep = 300;

        private static List<string[]> Read()
        {
            try { return File.Exists(FileName) ? File.ReadAllLines(FileName).Select(l => l.Split('\t')).Where(p => p.Length == 3).ToList() : new List<string[]>(); }
            catch (IOException) { return new List<string[]>(); }
            catch (UnauthorizedAccessException) { return new List<string[]>(); }
        }

        private static void Write(List<string[]> all)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                File.WriteAllLines(FileName, all.Skip(all.Count - Keep).Select(p => string.Join("\t", p)));
            }
            // Not remembering a video is no reason to stop working.
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        public static void Set(string subtitles, string video, double position)
        {
            string key = Path.GetFullPath(subtitles);
            List<string[]> all = Read().Where(p => !Same(p[0], key)).ToList();
            all.Add(new[] { key, video, ((long)Math.Max(0, position)).ToString(Util.Inv) });
            Write(all);
        }

        /// <summary>
        /// The video of a subtitle file, or null. When it was never loaded in this app, a video with the same name next to the
        /// file is taken, or the one that Aegisub wrote into it. The result can be a video that isn't there anymore.
        /// </summary>
        public static string Find(string subtitles, out double position)
        {
            position = 0;
            string key = Path.GetFullPath(subtitles);
            string[] known = Read().LastOrDefault(p => Same(p[0], key));
            if (known != null)
            {
                position = Util.ParseNum(known[2], 0);
                return known[1];
            }
            string beside = MediaFiles.Video.Concat(MediaFiles.Audio).Select(e => Path.ChangeExtension(key, e)).FirstOrDefault(File.Exists);
            if (beside != null) return beside;
            try
            {
                Match m = Path.GetExtension(key).ToLowerInvariant() == ".ass" ? Regex.Match(File.ReadAllText(key), @"^(?:Video|Audio) File:[ \t]*(\S[^\r\n]*)", RegexOptions.Multiline) : Match.Empty;
                string path = m.Success ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(key), m.Groups[1].Value.Trim())) : null;
                return path != null && File.Exists(path) ? path : null;
            }
            // Aegisub also writes things there that are no path, like "?dummy".
            catch (Exception) { return null; }
        }

        /// <summary>Keeps everything in place when a folder with subtitles moved.</summary>
        public static void Moved(Func<string, string> now)
        {
            List<string[]> all = Read();
            if (all.Count > 0) Write(all.Select(p => new[] { now(p[0]), now(p[1]), p[2] }).ToList());
        }
    }

    /// <summary>
    /// Windows only plays some kinds of video. For the others this makes a copy it can play, just for the preview.
    /// The user's own file is only read, and speech to text still listens to that one.
    /// </summary>
    public class MediaCopy
    {
        public static string Folder = Path.Combine(SpeechTools.Root, "playable");
        private const int KeepFiles = 8;
        private const long KeepBytes = 6L * 1000 * 1000 * 1000;

        private readonly object _lock = new object();
        private Process _process;
        private volatile bool _cancelled;

        /// <summary>Percent done, or -1 when unknown. Raised on a background thread.</summary>
        public Action<double> Progress;
        public bool Cancelled { get { return _cancelled; } }

        public void Cancel()
        {
            _cancelled = true;
            lock (_lock)
            {
                try { if (_process != null && !_process.HasExited) _process.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }

        /// <summary>The name of a copy depends on the file and when it was changed, so a new version of a video gets a new copy.</summary>
        internal static string NameFor(string path)
        {
            FileInfo f = new FileInfo(path);
            using (SHA256 sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(f.FullName.ToLowerInvariant() + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks + SoundTracks.Mark(path))).Take(12).Select(b => b.ToString("x2")));
        }

        /// <summary>The copy that was made earlier, or null.</summary>
        public static string Existing(string path)
        {
            try
            {
                if (!File.Exists(path) || !Directory.Exists(Folder)) return null;
                string found = Directory.GetFiles(Folder, NameFor(path) + ".m*").FirstOrDefault();
                if (found != null) File.SetLastAccessTimeUtc(found, DateTime.UtcNow);
                return found;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private class Info
        {
            public bool Video, Audio, VideoFits, AudioFits;
            public double Seconds;
        }

        private static readonly Regex StreamLine = new Regex(@"Stream #\d+:\d+.*?: (?<kind>Video|Audio): (?<codec>\w+)(?<rest>.*)");

        /// <summary>Reads what is in a file from ffmpeg's own description of it.</summary>
        private Info Look(string ffmpeg, string path)
        {
            List<string> lines = new List<string>();
            Run(ffmpeg, "-nostdin -hide_banner -i " + Quote(path), null, lines);
            Info info = new Info();
            foreach (string l in lines)
            {
                Match d = Regex.Match(l, @"Duration: (\d+):(\d+):([\d\.]+)");
                if (d.Success) info.Seconds = Util.ParseNum(d.Groups[1].Value, 0) * 3600 + Util.ParseNum(d.Groups[2].Value, 0) * 60 + Util.ParseNum(d.Groups[3].Value, 0);
                Match m = StreamLine.Match(l);
                // The cover picture of a song is also called a video.
                if (!m.Success || l.Contains("(attached pic)")) continue;
                string codec = m.Groups["codec"].Value;
                if (m.Groups["kind"].Value == "Video" && !info.Video)
                {
                    info.Video = true;
                    // 10-bit and 4:4:4 video has the same name, but Windows can't play it.
                    info.VideoFits = codec == "h264" && Regex.IsMatch(m.Groups["rest"].Value, @"\byuvj?420p\b");
                }
                else if (m.Groups["kind"].Value == "Audio" && !info.Audio)
                {
                    info.Audio = true;
                    info.AudioFits = codec == "aac" || codec == "mp3";
                }
            }
            return info;
        }

        /// <summary>True when the file has a real picture, for a video that Windows opened with only its sound.</summary>
        public bool HasPicture(string path)
        {
            string ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe");
            return ffmpeg != null && Look(ffmpeg, path).Video;
        }

        /// <summary>Makes the copy and returns where it is. "again" is for when a quick copy turned out not to play either.</summary>
        public string Make(string path, bool again)
        {
            if (!File.Exists(path)) throw new SpeechException("The file isn't there anymore.");
            Directory.CreateDirectory(Folder);
            SoundTracks.Of(path);
            bool other = SoundTracks.Mark(path).Length > 0;
            string name = Path.Combine(Folder, NameFor(path)), ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe");
            foreach (string old in Directory.GetFiles(Folder, Path.GetFileName(name) + ".*")) File.Delete(old);
            MakeRoom();
            string part = null, target;
            try
            {
                if (ffmpeg != null)
                {
                    Info info = Look(ffmpeg, path);
                    Stop();
                    if (!info.Video && !info.Audio) throw new SpeechException("There is no picture or sound in this file. It may be damaged, or not a video at all.");
                    target = name + (info.Video ? ".mp4" : ".m4a");
                    part = name + (info.Video ? ".part.mp4" : ".part.m4a");
                    string video = !info.Video ? "-vn " : info.VideoFits && !again && !(other && new FileInfo(path).Length > 1500000000) ? "-map 0:V:0 -c:v copy " :
                        // 720p is plenty for the preview. A full picture every second keeps jumping around in the video quick.
                        "-map 0:V:0 -c:v libx264 -preset ultrafast -crf 22 -pix_fmt yuv420p -g 30 -fpsmax 60 -vf \"scale=-2:'trunc(min(720,ih)/2)*2'\" ";
                    string audio = !info.Audio ? "-an " : (other ? SoundTracks.Map(path) : "-map 0:a:0 ") + (info.AudioFits && !again && !other ? "-c:a copy " : "-c:a aac -b:a 160k -ac 2 -af aresample=async=1:first_pts=0 ");
                    List<string> errors = new List<string>();
                    int code = Run(ffmpeg, "-nostdin -hide_banner -loglevel error -y -i " + Quote(path) + " " + video + audio + "-sn -dn -map_metadata -1 -map_chapters -1 -progress pipe:1 " + Quote(part), l =>
                    {
                        Match m = Regex.Match(l, @"^out_time_us=(\d+)");
                        if (m.Success && Progress != null) Progress(info.Seconds > 0 ? Math.Min(100, Util.ParseNum(m.Groups[1].Value, 0) / 10000 / info.Seconds) : -1);
                    }, errors);
                    if (code != 0) throw new SpeechException("This file can't be read. " + (errors.LastOrDefault(l => l.Trim().Length > 0) ?? ""));
                }
                else if (File.Exists(SpeechTools.Python))
                {
                    // WhisperX brings a video reader of its own.
                    string error = "", kind = "mp4";
                    part = name + ".part.mp4";
                    int code = Run(SpeechTools.Python, "-I -X utf8 " + Quote(SpeechJob.HelperFile()) + " playable " + Quote(path) + " " + Quote(part), l =>
                    {
                        Match m = Regex.Match(l, @"^@@(-?\d+) ");
                        if (m.Success && Progress != null) Progress(Util.ParseNum(m.Groups[1].Value, -1));
                        else if (l.StartsWith("@@! ")) error = l.Substring(4);
                        else if (l == "kind=m4a") kind = "m4a";
                    }, null);
                    if (code != 0) throw new SpeechException("This file can't be read. " + error);
                    target = name + "." + kind;
                }
                else throw new NeedsHelper();
                File.Move(part, target);
                return target;
            }
            finally { try { if (part != null && File.Exists(part)) File.Delete(part); } catch (IOException) { } }
        }

        private void Stop() { if (_cancelled) throw new OperationCanceledException(); }

        private int Run(string exe, string args, Action<string> line, List<string> errors)
        {
            using (Process p = new Process { StartInfo = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Folder } })
            {
                p.OutputDataReceived += (o, e) => { if (e.Data != null && line != null) line(e.Data); };
                p.ErrorDataReceived += (o, e) => { if (e.Data != null && errors != null) lock (errors) { errors.Add(e.Data); if (errors.Count > 300) errors.RemoveAt(0); } };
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

        /// <summary>Old copies go, so they don't fill the drive. They are made again when they are needed.</summary>
        private static void MakeRoom()
        {
            long total = 0;
            int n = 0;
            foreach (FileInfo f in new DirectoryInfo(Folder).GetFiles().OrderByDescending(f => f.LastAccessTimeUtc))
            {
                total += f.Length;
                if (++n < KeepFiles && total < KeepBytes) continue;
                try { f.Delete(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        public static long Size() { return Directory.Exists(Folder) ? new DirectoryInfo(Folder).GetFiles().Sum(f => f.Length) : 0; }

        public static void DeleteAll()
        {
            if (!Directory.Exists(Folder)) return;
            foreach (string f in Directory.GetFiles(Folder))
            {
                // The one that is playing now stays.
                try { File.Delete(f); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>A file that can only be opened with the parts that are downloaded once.</summary>
    public class NeedsHelper : SpeechException { public NeedsHelper() : base("Windows can't play this kind of file by itself.") { } }
}
