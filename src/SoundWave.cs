using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace YTColorSubtitles
{
    /// <summary>How loud a video is, measured 200 times a second: the highest point and the average of every measurement.</summary>
    public class SoundWave
    {
        public const int PerSecond = 200;
        private const double Ms = 1000.0 / PerSecond;

        // The first level has all measurements, and every next one half as many. So a whole movie is drawn as fast as one second of it.
        private readonly List<byte[]> _peak = new List<byte[]>(), _loud = new List<byte[]>();

        public int Count { get; private set; }
        /// <summary>Quiet videos are drawn bigger, up to this many times.</summary>
        public double Gain { get; private set; }

        /// <summary>The measurements are square roots from 0 to 255, which keeps quiet sounds apart.</summary>
        public SoundWave(byte[] peak, byte[] loud, int count)
        {
            Count = count;
            _peak.Add(peak);
            _loud.Add(loud);
            for (int n = count; n > 2000; n = (n + 1) / 2)
            {
                byte[] p = _peak[_peak.Count - 1], l = _loud[_loud.Count - 1], halfP = new byte[(n + 1) / 2], halfL = new byte[(n + 1) / 2];
                for (int i = 0; i < halfP.Length; i++)
                {
                    int b = Math.Min(n - 1, 2 * i + 1);
                    halfP[i] = Math.Max(p[2 * i], p[b]);
                    halfL[i] = (byte)((l[2 * i] + l[b] + 1) / 2);
                }
                _peak.Add(halfP);
                _loud.Add(halfL);
            }
            // One loud bang must not make the rest of the video look silent.
            int[] seen = new int[256];
            for (int i = 0; i < count; i++) seen[peak[i]]++;
            int top = 255, left = count / 300;
            while (top > 1 && (left -= seen[top]) >= 0) top--;
            Gain = Math.Min(8, 1 / Math.Pow(top / 255.0, 2));
        }

        public bool IsSilent { get { return Count == 0 || Gain >= 8 && _peak[_peak.Count - 1].Take((Count >> (_peak.Count - 1)) + 1).All(p => p < 6); } }

        private double Height(double stored)
        {
            // A little less than the real difference between quiet and loud, so soft voices stay visible.
            double v = stored / 255;
            return Math.Pow(Math.Min(1, v * v * Gain), 0.75);
        }

        /// <summary>How high the wave is between two moments, from 0 to 1.</summary>
        public void Read(double fromMs, double toMs, out double peak, out double loud)
        {
            peak = loud = 0;
            double a = fromMs / Ms, b = toMs / Ms;
            if (Count == 0 || b <= 0 || a >= Count) return;
            if (b - a < 1.5)
            {
                // Closer than the measurements are, so it goes from one to the next in a straight line.
                double at = Math.Max(0, Math.Min(Count - 1, (a + b) / 2 - 0.5));
                int i = (int)at, j = Math.Min(Count - 1, i + 1);
                peak = Height(_peak[0][i] + (_peak[0][j] - _peak[0][i]) * (at - i));
                loud = Height(_loud[0][i] + (_loud[0][j] - _loud[0][i]) * (at - i));
                return;
            }
            int level = 0;
            while (level < _peak.Count - 1 && (b - a) / (1 << (level + 1)) >= 1) level++;
            byte[] p = _peak[level], l = _loud[level];
            int last = (Count - 1) >> level, from = Math.Max(0, (int)a >> level), to = Math.Min(last, ((int)Math.Ceiling(b) - 1) >> level);
            int most = 0, sum = 0;
            for (int i = from; i <= to; i++) { most = Math.Max(most, p[i]); sum += l[i]; }
            if (to < from) return;
            peak = Height(most);
            loud = Height(sum / (double)(to - from + 1));
        }

        private List<long> _edges;

        /// <summary>The moments where it gets loud after a silence, and where it gets silent again. Good places for a subtitle to start and end.</summary>
        public List<long> Edges
        {
            get
            {
                if (_edges != null) return _edges;
                List<long> list = new List<long>();
                byte[] l = _loud[0];
                int[] seen = new int[256];
                for (int i = 0; i < Count; i++) seen[l[i]]++;
                // What is there in the most silent fifth of the video is noise.
                int noise = 0;
                for (int sum = 0; noise < 255 && (sum += seen[noise]) < Count / 5; noise++) { }
                double on = Math.Max(0.09, Height(noise) + 0.08), off = Math.Max(0.06, on * 0.65);
                const int Sound = 12, Silence = 26;
                bool loud = false;
                int since = 0;
                for (int i = 0; i < Count; i++)
                {
                    double h = Height(l[i]);
                    if (loud ? h >= off : h < on) { since = i + 1; continue; }
                    // The change has to last a moment, or it was only a click or a short stop.
                    if (i + 1 - since < (loud ? Silence : Sound)) continue;
                    // From there to where it really begins, or ends.
                    double quiet = Height(noise) + 0.02;
                    int at = since;
                    if (!loud) while (at > 0 && since - at < 44 && Height(l[at - 1]) > quiet) at--;
                    else while (at < Count - 1 && at - since < 30 && Height(l[at]) > quiet) at++;
                    long ms = (long)(at * Ms) / 10 * 10;
                    if (list.Count == 0 || ms > list[list.Count - 1]) list.Add(ms);
                    loud = !loud;
                    since = i + 1;
                }
                return _edges = list;
            }
        }

        // ---------------------------------------------------------------- In a file

        private const int Mark = 0x31575459;

        public void Save(string file)
        {
            string part = file + "." + Guid.NewGuid().ToString("N") + ".part";
            using (BinaryWriter w = new BinaryWriter(File.Create(part)))
            {
                w.Write(Mark);
                w.Write(Count);
                w.Write(_peak[0], 0, Count);
                w.Write(_loud[0], 0, Count);
            }
            if (File.Exists(file)) File.Delete(file);
            File.Move(part, file);
        }

        public static SoundWave Load(string file)
        {
            using (BinaryReader r = new BinaryReader(File.OpenRead(file)))
            {
                if (r.BaseStream.Length < 8 || r.ReadInt32() != Mark) return null;
                int n = r.ReadInt32();
                if (n < 0 || r.BaseStream.Length != 8 + 2L * n) return null;
                return new SoundWave(r.ReadBytes(n), r.ReadBytes(n), n);
            }
        }
    }

    /// <summary>Measures the sound of a video with ffmpeg, or with the reader that WhisperX brings. Read() blocks, so it belongs on a background thread.</summary>
    public class SoundReader
    {
        // Not a constant, so the tests have a folder of their own.
        public static string Folder = Path.Combine(SpeechTools.Root, "waves");
        private const int KeepFiles = 60, Rate = 16000, Step = Rate / SoundWave.PerSecond;

        private readonly object _lock = new object();
        private Process _process;
        private volatile bool _cancelled;
        private byte[] _peak = new byte[1 << 16], _loud = new byte[1 << 16];
        private int _count, _inStep, _top;
        private double _sum;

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

        /// <summary>True when this PC has a program that can read the sound.</summary>
        public static bool CanRead { get { return SpeechTools.FindOnPath("ffmpeg.exe") != null || File.Exists(SpeechTools.Python); } }

        /// <summary>Returns the sound of a file, or null when it has none. "soFar" gets what is there already, a few times a second.</summary>
        public SoundWave Read(string path, Action<SoundWave> soFar)
        {
            SoundTracks.Of(path);
            string known = Path.Combine(Folder, MediaCopy.NameFor(path) + ".wave");
            try
            {
                SoundWave old = File.Exists(known) ? SoundWave.Load(known) : null;
                if (old != null) { File.SetLastWriteTimeUtc(known, DateTime.UtcNow); return old.IsSilent ? null : old; }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            string ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe"), temp = null;
            try
            {
                int code;
                if (ffmpeg != null)
                    code = Run(ffmpeg, "-nostdin -hide_banner -loglevel error -i \"" + path + "\" " + SoundTracks.Map(path) + "-vn -sn -dn -af aresample=async=1:first_pts=0 -ac 1 -ar " + Rate + " -f s16le pipe:1", s => Measure(s, soFar));
                else if (File.Exists(SpeechTools.Python))
                {
                    temp = Path.Combine(SpeechTools.Root, "work", Guid.NewGuid().ToString("N") + ".wav");
                    Directory.CreateDirectory(Path.GetDirectoryName(temp));
                    code = Run(SpeechTools.Python, "-I -X utf8 \"" + SpeechJob.HelperFile() + "\" audio \"" + path + "\" \"" + temp + "\" " + SoundTracks.Chosen(path), s => s.CopyTo(Stream.Null));
                    if (code == 0 && File.Exists(temp))
                        using (FileStream f = File.OpenRead(temp)) { f.Position = Math.Min(44, f.Length); Measure(f, soFar); }
                }
                else return null;
                if (_cancelled) return null;
                SoundWave wave = Now();
                // A damaged file can stop halfway. What was read is still worth showing, but not worth remembering.
                if (code == 0 || _count == 0) Remember(wave, known);
                return wave.IsSilent ? null : wave;
            }
            finally
            {
                try { if (temp != null && File.Exists(temp)) File.Delete(temp); }
                catch (IOException) { }
            }
        }

        private SoundWave Now()
        {
            // The arrays go on growing here, so the window gets a copy.
            byte[] p = new byte[_count], l = new byte[_count];
            Buffer.BlockCopy(_peak, 0, p, 0, _count);
            Buffer.BlockCopy(_loud, 0, l, 0, _count);
            return new SoundWave(p, l, _count);
        }

        private void Measure(Stream s, Action<SoundWave> soFar)
        {
            byte[] buffer = new byte[1 << 16];
            int have = 0, n;
            Stopwatch clock = Stopwatch.StartNew();
            while ((n = s.Read(buffer, have, buffer.Length - have)) > 0)
            {
                if (_cancelled) return;
                have += n;
                for (int i = 0; i + 1 < have; i += 2)
                {
                    int v = (short)(buffer[i] | buffer[i + 1] << 8);
                    if (v < 0) v = -v;
                    if (v > _top) _top = v;
                    _sum += v * (double)v;
                    if (++_inStep == Step) Finish();
                }
                // A sample can be cut in two between one read and the next.
                buffer[0] = buffer[have - 1];
                have &= 1;
                if (clock.ElapsedMilliseconds > 350 && soFar != null) { soFar(Now()); clock.Restart(); }
            }
            if (_inStep > 0) Finish();
        }

        private void Finish()
        {
            if (_count == _peak.Length) { Array.Resize(ref _peak, _count * 2); Array.Resize(ref _loud, _count * 2); }
            _peak[_count] = (byte)Math.Round(Math.Sqrt(Math.Min(1, _top / 32767.0)) * 255);
            _loud[_count] = (byte)Math.Round(Math.Sqrt(Math.Min(1, Math.Sqrt(_sum / _inStep) / 32767)) * 255);
            _count++;
            _inStep = _top = 0;
            _sum = 0;
        }

        private int Run(string exe, string args, Action<Stream> read)
        {
            using (Process p = new Process { StartInfo = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } })
            {
                p.ErrorDataReceived += delegate { };
                lock (_lock)
                {
                    if (_cancelled) return -1;
                    p.Start();
                    _process = p;
                }
                // Playing the video and writing in the app go first.
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                p.BeginErrorReadLine();
                try { read(p.StandardOutput.BaseStream); }
                catch (IOException) { }
                if (_cancelled) Cancel();
                p.WaitForExit();
                lock (_lock) _process = null;
                return p.ExitCode;
            }
        }

        /// <summary>Kept in a small file, so a video that was open before has its waves right away.</summary>
        private static void Remember(SoundWave wave, string file)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                wave.Save(file);
                foreach (FileInfo old in new DirectoryInfo(Folder).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc).Skip(KeepFiles)) old.Delete();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
