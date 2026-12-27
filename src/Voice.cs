using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace YTColorSubtitles
{
    /// <summary>One piece that somebody recorded: when it starts in the video, and its sound.</summary>
    public class VoiceTake
    {
        /// <summary>In milliseconds of the video.</summary>
        public double Start;
        public short[] Sound = new short[0];
        private short[] _clear;

        public double End { get { return Start + Sound.Length * 1000.0 / VoiceSound.Rate; } }
        /// <summary>The same with less noise, and as loud as it should be.</summary>
        public short[] Clear { get { return _clear ?? (_clear = VoiceSound.Clean(Sound)); } }
    }

    /// <summary>What the sound of the video does while there is a voice over it.</summary>
    public enum VideoSound { Off, Quieter, Normal }

    /// <summary>Everything that was recorded for one video. A new recording takes the place of what was there before.</summary>
    public class VoiceTakes
    {
        public readonly List<VoiceTake> All = new List<VoiceTake>();
        /// <summary>Shorter rests of an old recording are only a click.</summary>
        private const int Least = VoiceSound.Rate / 10;

        public void Add(VoiceTake take)
        {
            if (take.Sound.Length == 0) return;
            foreach (VoiceTake old in All.Where(t => t.Start < take.End && t.End > take.Start).ToList())
            {
                All.Remove(old);
                int before = At(take.Start - old.Start), after = At(take.End - old.Start);
                if (before >= Least) All.Add(new VoiceTake { Start = old.Start, Sound = old.Sound.Take(before).ToArray() });
                if (old.Sound.Length - after >= Least) All.Add(new VoiceTake { Start = old.Start + after * 1000.0 / VoiceSound.Rate, Sound = old.Sound.Skip(after).ToArray() });
            }
            All.Add(take);
            All.Sort((a, b) => a.Start.CompareTo(b.Start));
        }

        private static int At(double ms) { return (int)Math.Round(ms * VoiceSound.Rate / 1000); }

        public VoiceTake Find(double ms) { return All.FirstOrDefault(t => t.Start <= ms && ms < t.End); }
        /// <summary>True when somebody talks at this moment, or nearly.</summary>
        public bool Talks(double ms, double near) { return All.Any(t => t.Start - near <= ms && ms < t.End + near); }
        public double Seconds { get { return All.Sum(t => t.Sound.Length) / (double)VoiceSound.Rate; } }

        /// <summary>Puts the voices into a piece of sound that starts at sample "from" of the video.</summary>
        public void Mix(float[] to, long from, bool clear)
        {
            foreach (VoiceTake t in All)
            {
                long begin = (long)Math.Round(t.Start * VoiceSound.Rate / 1000);
                if (begin >= from + to.Length || begin + t.Sound.Length <= from) continue;
                short[] s = clear ? t.Clear : t.Sound;
                for (long i = Math.Max(0, begin - from); i < to.Length && from + i < begin + s.Length; i++)
                {
                    int k = (int)(from + i - begin);
                    // A soft start and end, so there is no click.
                    float edge = Math.Min(1f, Math.Min(k, s.Length - 1 - k) / (VoiceSound.Rate * 0.008f));
                    to[i] += s[k] / 32768f * edge;
                }
            }
        }

        // ---------------------------------------------------------------- Kept in a folder, so they are there again the next time

        public void Save(string folder)
        {
            if (All.Count == 0)
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                return;
            }
            Directory.CreateDirectory(folder);
            // New files first and the list last, so there is never a list without its sounds.
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "list.txt" };
            StringBuilder list = new StringBuilder();
            foreach (VoiceTake t in All)
            {
                string name = VoiceSound.Mark(t.Sound) + ".wav";
                used.Add(name);
                if (!File.Exists(Path.Combine(folder, name))) VoiceSound.Write(Path.Combine(folder, name), t.Sound);
                list.AppendLine(t.Start.ToString("0.###", Util.Inv) + " " + name);
            }
            string file = Path.Combine(folder, "list.txt");
            File.WriteAllText(file + ".new", list.ToString());
            if (File.Exists(file)) File.Delete(file);
            File.Move(file + ".new", file);
            foreach (string old in Directory.GetFiles(folder).Where(f => !used.Contains(Path.GetFileName(f)))) File.Delete(old);
        }

        public static VoiceTakes Load(string folder)
        {
            VoiceTakes v = new VoiceTakes();
            string file = Path.Combine(folder, "list.txt");
            if (!File.Exists(file)) return v;
            foreach (string l in File.ReadAllLines(file))
            {
                string[] p = l.Split(new[] { ' ' }, 2);
                double start;
                if (p.Length < 2 || !double.TryParse(p[0], System.Globalization.NumberStyles.Float, Util.Inv, out start) || !File.Exists(Path.Combine(folder, p[1]))) continue;
                short[] s = VoiceSound.Read(Path.Combine(folder, p[1]));
                if (s.Length > 0) v.All.Add(new VoiceTake { Start = start, Sound = s });
            }
            return v;
        }
    }

    /// <summary>Works with sound: one channel, 48000 numbers every second, like videos have it.</summary>
    public static class VoiceSound
    {
        public const int Rate = 48000;

        public static void Head(BinaryWriter w, long bytes, int channels)
        {
            uint size = (uint)Math.Min(uint.MaxValue - 100, bytes);
            w.Write("RIFF".ToCharArray()); w.Write(size + 36); w.Write("WAVEfmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)channels);
            w.Write(Rate); w.Write(Rate * 2 * channels); w.Write((short)(2 * channels)); w.Write((short)16); w.Write("data".ToCharArray()); w.Write(size);
        }

        public static void Write(string file, short[] sound)
        {
            using (BinaryWriter w = new BinaryWriter(File.Create(file)))
            {
                Head(w, sound.Length * 2L, 1);
                byte[] b = new byte[sound.Length * 2];
                Buffer.BlockCopy(sound, 0, b, 0, b.Length);
                w.Write(b);
            }
        }

        /// <summary>Goes to where the sound begins in a WAV file.</summary>
        public static void SkipHead(Stream s)
        {
            byte[] b = new byte[8];
            s.Position = 12;
            while (s.Read(b, 0, 8) == 8)
            {
                if (Encoding.ASCII.GetString(b, 0, 4) == "data") return;
                s.Position += BitConverter.ToUInt32(b, 4);
            }
        }

        public static short[] Read(string file)
        {
            using (FileStream s = File.OpenRead(file))
            {
                SkipHead(s);
                byte[] b = new byte[Math.Max(0, s.Length - s.Position) / 2 * 2];
                int have = 0, n;
                while (have < b.Length && (n = s.Read(b, have, b.Length - have)) > 0) have += n;
                short[] sound = new short[have / 2];
                Buffer.BlockCopy(b, 0, sound, 0, sound.Length * 2);
                return sound;
            }
        }

        /// <summary>A name that belongs to exactly this sound.</summary>
        public static string Mark(short[] sound)
        {
            byte[] b = new byte[sound.Length * 2];
            Buffer.BlockCopy(sound, 0, b, 0, b.Length);
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create()) return string.Concat(sha.ComputeHash(b).Take(10).Select(x => x.ToString("x2")));
        }

        public static double Peak(short[] sound) { int top = 0; foreach (short s in sound) top = Math.Max(top, Math.Abs((int)s)); return top / 32768.0; }

        /// <summary>
        /// Takes the rumble away, makes the pauses quieter, evens out loud and quiet words, and brings everything to the same loudness.
        /// So a quiet microphone and a loud one sound alike.
        /// </summary>
        public static short[] Clean(short[] sound)
        {
            if (sound.Length < Rate / 20) return (short[])sound.Clone();
            double[] x = new double[sound.Length];
            // Everything below 85 is only rumble: steps, the desk, the computer.
            double a = Math.Exp(-2 * Math.PI * 85 / Rate);
            for (int pass = 0; pass < 2; pass++)
            {
                double last = 0, was = 0;
                for (int i = 0; i < x.Length; i++) { double v = pass == 0 ? sound[i] / 32768.0 : x[i], y = a * (last + v - was); was = v; last = y; x[i] = y; }
            }
            int step = Rate / 50, many = Math.Max(1, x.Length / step);
            double[] loud = new double[many];
            for (int i = 0; i < many; i++) { double s = 0; for (int k = i * step; k < (i + 1) * step; k++) s += x[k] * x[k]; loud[i] = Math.Sqrt(s / step); }
            double[] sorted = loud.OrderBy(v => v).ToArray();
            double talk = sorted[(int)((many - 1) * 0.9)], noise = sorted[(int)((many - 1) * 0.1)];
            // Nobody said anything, and making silence louder only makes noise.
            if (talk < 0.0008) return (short[])sound.Clone();
            double open = Math.Min(talk * 0.18, Math.Max(noise * 2.2, talk * 0.035)), level = 0.13 / talk;
            double gate = 1, held = 0, press = 1;
            short[] result = new short[sound.Length];
            double fast = 1 - Math.Exp(-1 / (0.004 * Rate)), slow = 1 - Math.Exp(-1 / (0.16 * Rate)), quick = 1 - Math.Exp(-1 / (0.012 * Rate)), back = 1 - Math.Exp(-1 / (0.2 * Rate));
            double power = 0;
            for (int i = 0; i < x.Length; i++)
            {
                // It looks a little ahead, so the first letter of a word isn't cut off.
                double near = loud[Math.Min(many - 1, (i + step) / step)];
                if (near > open) held = Rate * 0.18; else held--;
                double want = held > 0 ? 1 : 0.22;
                gate += (want - gate) * (want > gate ? fast : slow);
                double v = x[i] * level * gate;
                power += (v * v - power) * quick;
                double r = Math.Sqrt(power), less = r > 0.13 ? Math.Pow(0.13 / r, 0.55) : 1;
                press += (less - press) * (less < press ? quick : back);
                v *= press * 1.12;
                // The very top is made round and not cut off.
                if (Math.Abs(v) > 0.7) v = Math.Sign(v) * (0.7 + 0.24 * Math.Tanh((Math.Abs(v) - 0.7) / 0.24));
                result[i] = (short)Math.Round(v * 32767);
            }
            return result;
        }

        /// <summary>
        /// Puts the voices and the sound of the video together. "video" can be null when there is no sound to keep.
        /// The music goes down a moment before somebody talks, and comes back softly.
        /// </summary>
        public static void Join(Stream video, Stream to, VoiceTakes takes, bool clear, VideoSound kind, long samples, Action<double> progress)
        {
            const int Piece = Rate / 10;
            float[] voice = new float[Piece];
            byte[] read = new byte[Piece * 4], write = new byte[Piece * 4];
            double level = kind == VideoSound.Off ? 0 : 1;
            for (long at = 0; at < samples; at += Piece)
            {
                int n = (int)Math.Min(Piece, samples - at), have = 0, r;
                Array.Clear(voice, 0, Piece);
                takes.Mix(voice, at, clear);
                Array.Clear(read, 0, read.Length);
                if (video != null) while (have < n * 4 && (r = video.Read(read, have, n * 4 - have)) > 0) have += r;
                bool talks = kind == VideoSound.Quieter && takes.Talks((at + Piece / 2) * 1000.0 / Rate, 220);
                double want = kind == VideoSound.Off ? 0 : talks ? Quiet : 1, from = level;
                level += (want - level) * (want < level ? 0.45 : 0.28);
                for (int i = 0; i < n; i++)
                {
                    double k = from + (level - from) * i / n;
                    for (int c = 0; c < 2; c++)
                    {
                        double v = BitConverter.ToInt16(read, i * 4 + c * 2) / 32768.0 * k + voice[i];
                        if (Math.Abs(v) > 0.8) v = Math.Sign(v) * (0.8 + 0.18 * Math.Tanh((Math.Abs(v) - 0.8) / 0.18));
                        short s = (short)Math.Round(v * 32767);
                        write[i * 4 + c * 2] = (byte)s; write[i * 4 + c * 2 + 1] = (byte)(s >> 8);
                    }
                }
                to.Write(write, 0, n * 4);
                if (progress != null && at / Piece % 50 == 0) progress(at / (double)samples);
            }
        }
        /// <summary>How much of the sound of the video stays while somebody talks.</summary>
        public const double Quiet = 0.16;
    }

    /// <summary>Listens to a microphone. Windows does it with its oldest and simplest functions, which every PC has.</summary>
    public class MicIn : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] private struct Format { public short Tag, Channels; public int Rate, Bytes; public short Align, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)] internal struct Header { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct Caps { public short Maker, Product; public int Version; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public int Formats; public short Channels, Reserved; }
        [DllImport("winmm.dll")] private static extern int waveInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int waveInGetDevCapsW(IntPtr id, out Caps caps, int size);
        [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr h, int id, ref Format f, IntPtr call, IntPtr data, int flags);
        [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr h, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr h, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr h, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr h);

        private const int Buffers = 12, Samples = VoiceSound.Rate / 50, DoneFlag = 1;
        private static readonly int Size = Marshal.SizeOf(typeof(Header));
        /// <summary>For tests: a voice out of numbers in the place of a microphone.</summary>
        public static Func<long, short> Fake;

        private readonly object _lock = new object();
        private readonly List<short[]> _parts = new List<short[]>();
        private readonly Stopwatch _since = new Stopwatch();
        private readonly AutoResetEvent _event = new AutoResetEvent(false);
        private readonly Thread _thread;
        private readonly IntPtr[] _headers = new IntPtr[Buffers];
        private IntPtr _h;
        private long _count;
        private volatile bool _stop, _keep;
        private double _level;

        public static List<string> Names()
        {
            List<string> all = new List<string>();
            if (Fake != null) { all.Add("Test"); return all; }
            for (int i = 0; i < waveInGetNumDevs(); i++) { Caps c; if (waveInGetDevCapsW((IntPtr)i, out c, Marshal.SizeOf(typeof(Caps))) == 0) all.Add(c.Name); }
            return all;
        }

        /// <param name="number">The number in Names(), or -1 for the one that Windows uses.</param>
        public MicIn(int number)
        {
            if (Fake == null)
            {
                Format f = new Format { Tag = 1, Channels = 1, Rate = VoiceSound.Rate, Bytes = VoiceSound.Rate * 2, Align = 2, Bits = 16 };
                int code = waveInOpen(out _h, number, ref f, _event.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000);
                if (code != 0) { _h = IntPtr.Zero; throw new InvalidOperationException(code == 4 ? "Another program is using the microphone right now." : code == 2 || code == 6 ? "There is no microphone. Plug one in and try again." : "Windows doesn't let the app use the microphone (" + code + "). Look in the Windows settings under Privacy, Microphone."); }
                for (int i = 0; i < Buffers; i++)
                {
                    _headers[i] = Marshal.AllocHGlobal(Size + Samples * 2);
                    Marshal.StructureToPtr(new Header { Data = _headers[i] + Size, Length = Samples * 2 }, _headers[i], false);
                    waveInPrepareHeader(_h, _headers[i], Size);
                    waveInAddBuffer(_h, _headers[i], Size);
                }
                waveInStart(_h);
            }
            _since.Start();
            _thread = new Thread(Listen) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Microphone" };
            _thread.Start();
        }

        /// <summary>How loud it is right now, from 0 to 1.</summary>
        public double Level { get { lock (_lock) return _level * Math.Exp(-_since.Elapsed.TotalSeconds * 3); } }

        /// <summary>From now on everything is kept.</summary>
        public void Begin() { lock (_lock) { _parts.Clear(); _count = 0; _keep = true; } }

        /// <summary>How much was recorded up to this moment, in milliseconds. The part that Windows hasn't handed over yet counts too.</summary>
        public double Recorded { get { lock (_lock) return _count * 1000.0 / VoiceSound.Rate + Math.Min(40, _since.Elapsed.TotalMilliseconds); } }

        public short[] End()
        {
            lock (_lock)
            {
                _keep = false;
                short[] all = new short[_parts.Sum(p => p.Length)];
                int at = 0;
                foreach (short[] p in _parts) { p.CopyTo(all, at); at += p.Length; }
                _parts.Clear();
                return all;
            }
        }

        private void Got(short[] part)
        {
            int top = 0;
            foreach (short s in part) top = Math.Max(top, Math.Abs((int)s));
            lock (_lock)
            {
                _level = Math.Max(top / 32768.0, _level * 0.82);
                if (_keep) { _parts.Add(part); _count += part.Length; }
                _since.Restart();
            }
        }

        private void Listen()
        {
            int next = 0;
            long made = 0;
            Stopwatch clock = Stopwatch.StartNew();
            while (!_stop)
            {
                if (Fake != null)
                {
                    Thread.Sleep(8);
                    while (!_stop && made + Samples <= clock.Elapsed.TotalSeconds * VoiceSound.Rate) { short[] p = new short[Samples]; for (int i = 0; i < Samples; i++) p[i] = Fake(made + i); made += Samples; Got(p); }
                    continue;
                }
                _event.WaitOne(100);
                for (int k = 0; k < Buffers && !_stop; k++)
                {
                    Header h = (Header)Marshal.PtrToStructure(_headers[next], typeof(Header));
                    if ((h.Flags & DoneFlag) == 0) break;
                    short[] part = new short[h.Recorded / 2];
                    Marshal.Copy(h.Data, part, 0, part.Length);
                    waveInAddBuffer(_h, _headers[next], Size);
                    next = (next + 1) % Buffers;
                    if (part.Length > 0) Got(part);
                }
            }
        }

        public void Dispose()
        {
            if (_stop) return;
            _stop = true;
            _event.Set();
            _thread.Join(1000);
            if (_h == IntPtr.Zero) return;
            waveInReset(_h);
            foreach (IntPtr p in _headers) { waveInUnprepareHeader(_h, p, Size); Marshal.FreeHGlobal(p); }
            waveInClose(_h);
            _h = IntPtr.Zero;
        }
    }

    /// <summary>Plays the recordings next to the video, and stays exactly in time with it.</summary>
    public class VoiceOut : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] private struct Format { public short Tag, Channels; public int Rate, Bytes; public short Align, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)] private struct Time { public int Kind; public uint Value; public int Rest; }
        [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr h, int id, ref Format f, IntPtr call, IntPtr data, int flags);
        [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr h, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr h, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr h, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr h);
        [DllImport("winmm.dll")] private static extern int waveOutGetPosition(IntPtr h, ref Time t, int size);

        private const int Buffers = 6, Samples = VoiceSound.Rate / 50, DoneFlag = 1;
        private static readonly int Size = Marshal.SizeOf(typeof(MicIn.Header));
        private readonly Action<float[], long> _fill;
        private readonly object _lock = new object();
        private readonly AutoResetEvent _event = new AutoResetEvent(false);
        private readonly IntPtr[] _headers = new IntPtr[Buffers];
        private readonly Thread _thread;
        private IntPtr _h;
        private long _next, _written, _calm;
        private volatile bool _stop;

        /// <summary>For tests on a PC without a speaker.</summary>
        public bool Works { get { return _h != IntPtr.Zero; } }
        /// <summary>How often it had to jump to stay together with the video.</summary>
        public int Jumps { get; private set; }

        /// <param name="fill">Fills a piece of sound that starts at this sample of the video.</param>
        public VoiceOut(double ms, Action<float[], long> fill)
        {
            _fill = fill;
            _next = (long)(ms * VoiceSound.Rate / 1000);
            Format f = new Format { Tag = 1, Channels = 1, Rate = VoiceSound.Rate, Bytes = VoiceSound.Rate * 2, Align = 2, Bits = 16 };
            if (waveOutOpen(out _h, -1, ref f, _event.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000) != 0) { _h = IntPtr.Zero; return; }
            for (int i = 0; i < Buffers; i++)
            {
                _headers[i] = Marshal.AllocHGlobal(Size + Samples * 2);
                Marshal.StructureToPtr(new MicIn.Header { Data = _headers[i] + Size, Length = Samples * 2 }, _headers[i], false);
                waveOutPrepareHeader(_h, _headers[i], Size);
                Send(i);
            }
            _thread = new Thread(Play) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Voice" };
            _thread.Start();
        }

        private void Send(int i)
        {
            float[] v = new float[Samples];
            long at;
            lock (_lock) { at = _next; _next += Samples; _written += Samples; }
            if (at >= 0) _fill(v, at);
            short[] s = new short[Samples];
            for (int k = 0; k < Samples; k++) s[k] = (short)(Math.Max(-1f, Math.Min(1f, v[k])) * 32767);
            Marshal.Copy(s, 0, _headers[i] + Size, Samples);
            waveOutWrite(_h, _headers[i], Size);
        }

        private void Play()
        {
            int next = 0;
            while (!_stop)
            {
                _event.WaitOne(100);
                for (int k = 0; k < Buffers && !_stop; k++)
                {
                    MicIn.Header h = (MicIn.Header)Marshal.PtrToStructure(_headers[next], typeof(MicIn.Header));
                    if ((h.Flags & DoneFlag) == 0) break;
                    Send(next);
                    next = (next + 1) % Buffers;
                }
            }
        }

        /// <summary>Tells it where the video is. When both are more than a blink apart, the voice jumps to the right place.</summary>
        public void Sync(double ms)
        {
            if (_h == IntPtr.Zero || _stop) return;
            Time t = new Time { Kind = 2 };
            if (waveOutGetPosition(_h, ref t, Marshal.SizeOf(typeof(Time))) != 0 || t.Kind != 2) return;
            lock (_lock)
            {
                // What was sent before the last jump still has to be played.
                if (t.Value < _calm) return;
                double heard = _next - (_written - (long)t.Value), off = ms * VoiceSound.Rate / 1000 - heard;
                if (Math.Abs(off) < VoiceSound.Rate * 0.045) return;
                _next += (long)off;
                _calm = _written;
                Jumps++;
            }
        }

        public void Dispose()
        {
            if (_stop) return;
            _stop = true;
            if (_h == IntPtr.Zero) return;
            _event.Set();
            _thread.Join(1000);
            waveOutReset(_h);
            foreach (IntPtr p in _headers) { waveOutUnprepareHeader(_h, p, Size); Marshal.FreeHGlobal(p); }
            waveOutClose(_h);
            _h = IntPtr.Zero;
        }
    }

    public partial class SpeechJob
    {
        /// <summary>
        /// Saves the voices: alone as a sound file that is as long as the video, or together with the video. The picture isn't changed, it is only copied over.
        /// </summary>
        public string SaveVoice(string media, VoiceTakes takes, bool clear, VideoSound kind, double length, bool picture, string to)
        {
            return InWork(() =>
            {
                long samples = (long)(Math.Max(length, takes.All.Count == 0 ? 0 : takes.All.Max(t => t.End)) * VoiceSound.Rate / 1000);
                if (Path.GetExtension(to).ToLowerInvariant() == ".wav")
                {
                    using (FileStream f = File.Create(to))
                    {
                        BinaryWriter w = new BinaryWriter(f);
                        VoiceSound.Head(w, samples * 4, 2);
                        w.Flush();
                        VoiceSound.Join(null, f, takes, clear, VideoSound.Off, samples, p => { Stop(); Say(p * 100, "Writing your voice"); });
                    }
                    return to;
                }
                string ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe"), old = Path.Combine(_work, "video.wav"), mixed = Path.Combine(_work, "mixed.wav"), error = null;
                if (ffmpeg == null) EnsureWhisperX();
                Action<string> look = l => { if (l.StartsWith("@@! ")) error = l.Substring(4); };
                bool sound = kind != VideoSound.Off;
                List<string> tail = new List<string>();
                if (sound)
                {
                    Say(3, "Reading the sound of the video");
                    int code = ffmpeg != null ? Start(ffmpeg, "-nostdin -hide_banner -loglevel error -y -i " + Quote(media) + " " + SoundTracks.Map(media) + "-vn -sn -dn -af aresample=async=1:first_pts=0 -ac 2 -ar " + VoiceSound.Rate + " -c:a pcm_s16le " + Quote(old), null, tail)
                        : Start(SpeechTools.Python, "-I -X utf8 " + Quote(HelperFile()) + " sound48 " + Quote(media) + " " + Quote(old) + " " + SoundTracks.Chosen(media), look, tail);
                    // A video without any sound is fine too.
                    if (code != 0 || !File.Exists(old)) sound = false;
                }
                Stop();
                using (FileStream video = sound ? File.OpenRead(old) : null)
                using (FileStream f = File.Create(mixed))
                {
                    if (video != null) VoiceSound.SkipHead(video);
                    BinaryWriter w = new BinaryWriter(f);
                    VoiceSound.Head(w, samples * 4, 2);
                    w.Flush();
                    VoiceSound.Join(video, f, takes, clear, kind, samples, p => { Stop(); Say(20 + p * 40, "Putting your voice in"); });
                }
                Say(62, "Saving the video");
                // First under another name, so there is never half a video.
                string half = Path.Combine(Path.GetDirectoryName(to), "~" + Path.GetFileName(to));
                try
                {
                    tail.Clear();
                    int done = ffmpeg != null ? Start(ffmpeg, "-nostdin -hide_banner -loglevel error -y " + (picture ? "-i " + Quote(media) + " " : "") + "-i " + Quote(mixed) + (picture ? " -map 0:v:0 -map 1:a:0 -c:v copy" : "") + " -c:a aac -b:a 192k -movflags +faststart " + Quote(half), null, tail)
                        : Start(SpeechTools.Python, "-I -X utf8 " + Quote(HelperFile()) + " join " + Quote(picture ? media : "-") + " " + Quote(mixed) + " " + Quote(half), look, tail);
                    if (done != 0 || !File.Exists(half)) throw new SpeechException("The video couldn't be saved. " + (error ?? tail.LastOrDefault() ?? ""));
                    if (File.Exists(to)) File.Delete(to);
                    File.Move(half, to);
                }
                finally { if (File.Exists(half)) File.Delete(half); }
                Say(100, "Done");
                return to;
            });
        }
    }
}
