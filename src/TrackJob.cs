using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace YTColorSubtitles
{
    /// <summary>Follows a spot in a video file, forward and backward from the moment it was clicked. Run() blocks, so it belongs on a background thread.</summary>
    public class TrackJob
    {
        public const int Fps = 30;
        /// <summary>Longer parts would need too much memory, and nobody follows one thing for so long.</summary>
        public const double LongestMs = 120000;
        /// <summary>How big the longer side of the small pictures is, and how big the square around the spot.</summary>
        private const int Side = 384, Radius = 16;

        public string Video;
        /// <summary>The size of the video's picture.</summary>
        public double Width, Height;
        /// <summary>The time and the place of the click. The place is in percent.</summary>
        public double At, X, Y;
        public double From, To;
        public Action<double> Progress;

        /// <summary>What went wrong, in words for the user, or null.</summary>
        public string Problem { get; private set; }
        public Track Result { get; private set; }
        /// <summary>Since when it can't be seen anymore, and until when it couldn't be seen before. Null when everything is fine.</summary>
        public double? LostAt { get; private set; }
        public double? HiddenUntil { get; private set; }

        private readonly object _lock = new object();
        private Process _process;
        private volatile bool _stop;
        public bool Stopped { get { return _stop; } }

        public void Stop()
        {
            _stop = true;
            lock (_lock)
            {
                try { if (_process != null && !_process.HasExited) _process.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }

        public static bool CanRead { get { return SpeechTools.FindOnPath("ffmpeg.exe") != null || File.Exists(SpeechTools.Python); } }

        public void Run()
        {
            From = Math.Max(0, From);
            if (To - From > LongestMs) { From = Math.Max(From, At - LongestMs / 2); To = Math.Min(To, From + LongestMs); }
            double big = Math.Max(Width, Height), k = big > 0 ? Side / big : 1;
            int w = Math.Max(16, (int)Math.Round(Width * k / 2) * 2), h = Math.Max(16, (int)Math.Round(Height * k / 2) * 2);
            List<SpotFinder.Gray> all;
            try { all = Read(w, h); }
            catch (IOException e) { Problem = e.Message; return; }
            catch (System.ComponentModel.Win32Exception e) { Problem = e.Message; return; }
            if (_stop) return;
            if (all.Count == 0) { Problem = "This part of the video can't be read."; return; }
            Find(all, w, h);
        }

        private List<SpotFinder.Gray> Read(int w, int h)
        {
            string ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe"), start = (From / 1000).ToString("0.000", Util.Inv), length = ((To - From) / 1000 + 0.1).ToString("0.000", Util.Inv);
            string exe = ffmpeg ?? SpeechTools.Python, args = ffmpeg != null
                ? "-nostdin -hide_banner -loglevel error -ss " + start + " -i \"" + Video + "\" -t " + length + " -an -sn -dn -vf \"fps=" + Fps + ",scale=" + w + ":" + h + ":flags=area,format=gray\" -f rawvideo pipe:1"
                : "-I -X utf8 \"" + SpeechJob.HelperFile() + "\" pictures \"" + Video + "\" " + start + " " + length + " " + w + " " + h + " " + Fps;
            List<SpotFinder.Gray> all = new List<SpotFinder.Gray>();
            int want = Math.Max(1, (int)((To - From) / 1000 * Fps));
            using (Process p = new Process { StartInfo = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } })
            {
                p.ErrorDataReceived += delegate { };
                lock (_lock) { if (_stop) return all; p.Start(); _process = p; }
                p.BeginErrorReadLine();
                Stream s = p.StandardOutput.BaseStream;
                while (!_stop)
                {
                    byte[] b = new byte[w * h];
                    int at = 0, n;
                    while (at < b.Length && (n = s.Read(b, at, b.Length - at)) > 0) at += n;
                    if (at < b.Length) break;
                    all.Add(new SpotFinder.Gray { W = w, H = h, P = b });
                    if (Progress != null && all.Count % 15 == 0) Progress(Math.Min(0.5, 0.5 * all.Count / want));
                }
                p.WaitForExit();
                lock (_lock) _process = null;
            }
            return all;
        }

        /// <summary>One try to follow the spot, with a small, a medium or a big piece of the picture around it.</summary>
        private class Try
        {
            public Track.Spot?[] Seen;
            /// <summary>How far from the click it ends when it goes all the way back, in percent.</summary>
            public double Off;
            /// <summary>How far it moves at most.</summary>
            public double Way;
            public int Many;
        }

        /// <summary>Only for the tests: pictures that don't come out of a file.</summary>
        public void Find(List<SpotFinder.Gray> all, int w, int h)
        {
            int click = Math.Max(0, Math.Min(all.Count - 1, (int)Math.Round((At - From) * Fps / 1000)));
            // Somebody can click into the middle of a big head, where it is all one color or something behind it shows. A bigger piece in a
            // smaller picture knows more about the head, and a smaller one is better for small things. So all of them have a try.
            List<Try> tries = new List<Try>();
            Track.Spot?[] ground = null;
            for (int size = 0; size < 3; size++)
            {
                if (size == 1) ground = Ground(all, click);
                if (SpotFinder.IsClear(all[click], X / 100 * all[click].W, Y / 100 * all[click].H, Radius)) tries.Add(Follow(all, click, size));
                if (_stop) return;
                all = all.Select(g => g.Half).ToList();
                if (Progress != null) Progress(0.5 + (size + 1) / 6.0);
            }
            if (tries.Count == 0) { Problem = "There is nothing to hold on to at this spot, everything around it looks the same. Click on an edge, a face or something with a pattern."; return; }
            // A try that moves exactly like the edges of the picture holds on to the background, for example to a door behind a head that is only a ring.
            if (tries.Count > 1)
            {
                List<Try> own = tries.Where(t => !Same(t, ground)).ToList();
                if (Told != null) Told("not the background: " + string.Join(" ", own.Select(t => tries.IndexOf(t).ToString(Util.Inv))));
                if (own.Count > 0) tries = own;
            }
            // Whoever comes back to the click has followed one thing all the time. A small piece is more exact, so it wins when it does that well.
            double most = tries.Max(t => t.Many);
            Try best = tries.FirstOrDefault(t => t.Off < 1 && (t.Many > most * 0.7 || tries.Where(b => b.Many > t.Many / 0.7).All(b => Sticks(b, t, ground)))) ?? tries.OrderBy(t => t.Off + (1 - t.Many / most) * 10).First();
            Track.Spot?[] seen = best.Seen;
            int last = Array.FindLastIndex(seen, s => s != null), first = Array.FindIndex(seen, s => s != null);
            if (all.Count - 1 - last > Fps * 0.4) LostAt = TimeOf(last);
            if (first > Fps * 0.4) HiddenUntil = TimeOf(first);
            // While it was hidden, it goes straight on to where it came out again.
            Result = new Track((long)At, Track.Smooth(seen.Where(s => s != null).Select(s => s.Value).ToList()));
        }

        /// <summary>How the background moves: what most of the spots near the edges of the picture do. Null when nobody can tell.</summary>
        private Track.Spot?[] Ground(List<SpotFinder.Gray> all, int click)
        {
            int w = all[0].W, h = all[0].H;
            List<Track.Spot?[]> ways = new List<Track.Spot?[]>();
            foreach (double[] at in new[] { new[] { 9.0, 12 }, new[] { 34.0, 10 }, new[] { 66.0, 10 }, new[] { 91.0, 12 }, new[] { 8.0, 50 }, new[] { 92.0, 50 }, new[] { 9.0, 88 }, new[] { 34.0, 90 }, new[] { 66.0, 90 }, new[] { 91.0, 88 } })
            {
                double sx = at[0] / 100 * w, sy = at[1] / 100 * h;
                if (Math.Abs(at[0] - X) < 20 && Math.Abs(at[1] - Y) < 30 || !SpotFinder.IsClear(all[click], sx, sy, Radius / 2)) continue;
                Track.Spot?[] way = new Track.Spot?[all.Count];
                foreach (int step in new[] { 1, -1 })
                {
                    SpotFinder f = new SpotFinder(all[click], sx, sy, Radius / 2);
                    for (int i = click + step; i >= 0 && i < all.Count && f.Sees; i += step)
                    {
                        if (_stop) return null;
                        f.Next(all[i]);
                        if (f.Sees) way[i] = new Track.Spot { X = (f.X - sx) / w * 100, Y = (f.Y - sy) / h * 100 };
                    }
                }
                ways.Add(way);
            }
            if (ways.Count < 3) return null;
            Func<List<double>, double> middle = v => { v.Sort(); return v[v.Count / 2]; };
            return Enumerable.Range(0, all.Count).Select(i =>
            {
                List<Track.Spot> there = ways.Where(v => v[i] != null).Select(v => v[i].Value).ToList();
                return there.Count < 3 ? (Track.Spot?)null : new Track.Spot { X = middle(there.Select(s => s.X).ToList()), Y = middle(there.Select(s => s.Y).ToList()) };
            }).ToArray();
        }

        /// <summary>True when the bigger piece only sticks to the background from where the smaller one can't see the thing anymore. Then it is really gone.</summary>
        private static bool Sticks(Try big, Try small, Track.Spot?[] ground)
        {
            if (ground == null) return false;
            int last = Array.FindLastIndex(small.Seen, s => s != null), first = Array.FindIndex(small.Seen, s => s != null);
            foreach (IEnumerable<int> part in new[] { Enumerable.Range(last + 6, Math.Max(0, ground.Length - last - 6)), Enumerable.Range(0, Math.Max(0, first - 6)) })
            {
                List<double[]> off = part.Where(i => big.Seen[i] != null && ground[i] != null).Select(i => new[] { big.Seen[i].Value.X - ground[i].Value.X, big.Seen[i].Value.Y - ground[i].Value.Y }).ToList();
                if (off.Count > 5 && (off.Max(o => o[0]) - off.Min(o => o[0]) > 1.5 || off.Max(o => o[1]) - off.Min(o => o[1]) > 1.5)) return false;
            }
            return true;
        }

        private bool Same(Try t, Track.Spot?[] ground)
        {
            if (ground == null) return false;
            double off = 0;
            int n = 0;
            for (int i = 0; i < ground.Length; i++)
            {
                if (t.Seen[i] == null || ground[i] == null) continue;
                double dx = t.Seen[i].Value.X - X - ground[i].Value.X, dy = t.Seen[i].Value.Y - Y - ground[i].Value.Y;
                off = Math.Max(off, Math.Sqrt(dx * dx + dy * dy));
                n++;
            }
            return n > 3 && off < 1.5;
        }

        private Try Follow(List<SpotFinder.Gray> all, int click, int size)
        {
            int w = all[0].W, h = all[0].H;
            Try t = new Try { Seen = new Track.Spot?[all.Count] };
            t.Seen[click] = new Track.Spot { At = TimeOf(click), X = X, Y = Y };
            foreach (int step in new[] { 1, -1 })
            {
                int end = click;
                SpotFinder f = new SpotFinder(all[click], X / 100 * w, Y / 100 * h, Radius);
                for (int i = click + step; i >= 0 && i < all.Count; i += step)
                {
                    if (_stop) return t;
                    f.Next(all[i]);
                    // After a cut everything is somewhere else, and only something that looks exactly the same is the same thing.
                    bool cut = f.Sure < 0.9 && Change(all[i - step], all[i]) > 38;
                    if (cut) break;
                    if (f.Sees) { t.Seen[i] = new Track.Spot { At = TimeOf(i), X = f.X / w * 100, Y = f.Y / h * 100 }; end = i; }
                }
                if (end == click) continue;
                SpotFinder back = new SpotFinder(all[end], t.Seen[end].Value.X / 100 * w, t.Seen[end].Value.Y / 100 * h, Radius);
                for (int i = end - step; i != click - step; i -= step) { if (_stop) return t; back.Next(all[i]); }
                double dx = back.X / w * 100 - X, dy = back.Y / h * 100 - Y;
                t.Off = Math.Max(t.Off, back.Sees ? Math.Sqrt(dx * dx + dy * dy) : 50);
            }
            List<Track.Spot> way = t.Seen.Where(s => s != null).Select(s => s.Value).ToList();
            t.Many = way.Count;
            t.Way = Math.Max(way.Max(s => s.X) - way.Min(s => s.X), way.Max(s => s.Y) - way.Min(s => s.Y));
            if (Told != null) Told("size " + size + ": off " + t.Off.ToString("0.00", Util.Inv) + ", way " + t.Way.ToString("0.0", Util.Inv) + ", seen " + t.Many);
            return t;
        }

        /// <summary>For the tests: what every try has found.</summary>
        public Action<string> Told;
        private long TimeOf(int picture) { return (long)Math.Round(From + picture * 1000.0 / Fps); }

        /// <summary>How different two pictures are, from 0 to 255.</summary>
        private static double Change(SpotFinder.Gray a, SpotFinder.Gray b)
        {
            long sum = 0;
            int n = 0;
            for (int i = 0; i < a.P.Length; i += 7) { sum += Math.Abs(a.P[i] - b.P[i]); n++; }
            return (double)sum / n;
        }
    }
}