using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace YTColorSubtitles
{
    /// <summary>
    /// The way of something in the video that a subtitle follows. The times are the ones of the video, and the places are parts of its picture in percent.
    /// It is kept in the "Effect" field of the subtitle, where other programs leave it alone.
    /// </summary>
    public class Track
    {
        public struct Spot { public long At; public double X, Y; }

        private const string Word = "follow";
        public readonly List<Spot> Spots;
        /// <summary>At this time the subtitle is exactly where its own position says. At other times it is as far away from there as the thing has moved.</summary>
        public readonly long Home;

        public Track(long home, IEnumerable<Spot> spots) { Home = home; Spots = spots.OrderBy(s => s.At).ToList(); }

        public static bool Has(SubLine l) { return l.Effect.StartsWith(Word + " ", StringComparison.Ordinal); }

        /// <summary>The way that a subtitle follows, or null.</summary>
        public static Track Of(SubLine l)
        {
            if (!Has(l)) return null;
            string[] parts = l.Effect.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            List<Spot> spots = new List<Spot>();
            foreach (string p in parts.Skip(2))
            {
                string[] n = p.Split(':');
                if (n.Length == 3) spots.Add(new Spot { At = (long)Util.ParseNum(n[0], 0), X = Util.ParseNum(n[1], 50), Y = Util.ParseNum(n[2], 50) });
            }
            return parts.Length < 3 || spots.Count == 0 ? null : new Track((long)Util.ParseNum(parts[1], 0), spots);
        }

        /// <summary>Only the part that a subtitle needs, with a little room for longer times.</summary>
        public string For(long start, long end)
        {
            int from = Math.Max(0, Spots.FindLastIndex(s => s.At <= start - 1000)), to = Spots.FindIndex(s => s.At >= end + 1000);
            StringBuilder b = new StringBuilder(Word).Append(' ').Append(Home.ToString(Util.Inv));
            // The place at home has to stay, because everything is measured from there.
            IEnumerable<Spot> need = Spots.Skip(from).Take((to < 0 ? Spots.Count : to + 1) - from);
            if (Home < need.First().At || Home > need.Last().At) need = need.Concat(new[] { new Spot { At = Home, X = At(Home).X, Y = At(Home).Y } }).OrderBy(s => s.At);
            foreach (Spot s in need) b.Append(' ').Append(s.At.ToString(Util.Inv)).Append(':').Append(Util.Num(Math.Round(s.X, 2))).Append(':').Append(Util.Num(Math.Round(s.Y, 2)));
            return b.ToString();
        }

        /// <summary>Where the thing is at a time. Before the start and after the end it stays where it was.</summary>
        public Spot At(double ms)
        {
            if (ms <= Spots[0].At) return Spots[0];
            int i = Spots.FindIndex(s => s.At >= ms);
            if (i < 0) return Spots[Spots.Count - 1];
            Spot a = Spots[i - 1], b = Spots[i];
            double k = b.At == a.At ? 1 : (ms - a.At) / (b.At - a.At);
            return new Spot { At = (long)ms, X = a.X + (b.X - a.X) * k, Y = a.Y + (b.Y - a.Y) * k };
        }

        /// <summary>How far away from its own position a subtitle is at a time, in percent of the picture.</summary>
        public double[] Away(double ms) { Spot now = At(ms), home = At(Home); return new[] { now.X - home.X, now.Y - home.Y }; }

        /// <summary>
        /// Takes the shaking out of a way and leaves away what can be drawn as a straight line. Somebody who stands still stays exactly still.
        /// </summary>
        public static List<Spot> Smooth(List<Spot> raw)
        {
            if (raw.Count < 3) return raw;
            // A short moving average. The ends have fewer neighbors, always the same number on both sides, so nothing gets late.
            List<Spot> soft = raw.Select((s, i) =>
            {
                int r = Math.Min(3, Math.Min(i, raw.Count - 1 - i));
                double sum = 0, x = 0, y = 0;
                for (int k = -r; k <= r; k++) { double w = r + 1 - Math.Abs(k); sum += w; x += raw[i + k].X * w; y += raw[i + k].Y * w; }
                // It only takes out trembling. A real jump stays as sharp as it is.
                double dx = x / sum - s.X, dy = y / sum - s.Y, off = Math.Sqrt(dx * dx + dy * dy), most = Trembling / Math.Max(Trembling, off);
                return new Spot { At = s.At, X = s.X + dx * most, Y = s.Y + dy * most };
            }).ToList();
            bool[] keep = new bool[soft.Count];
            keep[0] = keep[soft.Count - 1] = true;
            Thin(soft, 0, soft.Count - 1, keep);
            return soft.Where((s, i) => keep[i]).ToList();
        }

        private const double Fine = 0.16, Trembling = 0.3;

        private static void Thin(List<Spot> s, int a, int b, bool[] keep)
        {
            Stack<int[]> todo = new Stack<int[]>();
            todo.Push(new[] { a, b });
            while (todo.Count > 0)
            {
                int[] t = todo.Pop();
                double worst = 0;
                int at = -1;
                for (int i = t[0] + 1; i < t[1]; i++)
                {
                    double k = (double)(s[i].At - s[t[0]].At) / Math.Max(1, s[t[1]].At - s[t[0]].At);
                    double dx = s[i].X - (s[t[0]].X + (s[t[1]].X - s[t[0]].X) * k), dy = s[i].Y - (s[t[0]].Y + (s[t[1]].Y - s[t[0]].Y) * k), off = Math.Sqrt(dx * dx + dy * dy);
                    if (off > worst) { worst = off; at = i; }
                }
                if (at < 0 || worst < Fine) continue;
                keep[at] = true;
                todo.Push(new[] { t[0], at });
                todo.Push(new[] { at, t[1] });
            }
        }
    }

    /// <summary>
    /// Follows a spot through the pictures of a video. It knows how the spot looked when it was clicked and how it looked a moment ago:
    /// the second keeps up with somebody who turns around, and the first stops it from slowly drifting away.
    /// </summary>
    public class SpotFinder
    {
        /// <summary>One gray picture.</summary>
        public class Gray
        {
            public int W, H;
            public byte[] P;
            private Gray _half;
            public Gray Half
            {
                get
                {
                    if (_half != null) return _half;
                    Gray h = new Gray { W = W / 2, H = H / 2, P = new byte[(W / 2) * (H / 2)] };
                    for (int y = 0; y < h.H; y++) for (int x = 0; x < h.W; x++) { int i = 2 * y * W + 2 * x; h.P[y * h.W + x] = (byte)((P[i] + P[i + 1] + P[i + W] + P[i + W + 1] + 2) / 4); }
                    return _half = h;
                }
            }
            public double At(double x, double y)
            {
                x = Math.Max(0, Math.Min(W - 1.001, x)); y = Math.Max(0, Math.Min(H - 1.001, y));
                int a = (int)x, b = (int)y;
                double u = x - a, v = y - b;
                int i = b * W + a;
                return (P[i] * (1 - u) + P[i + 1] * u) * (1 - v) + (P[i + W] * (1 - u) + P[i + W + 1] * u) * v;
            }
        }

        /// <summary>A little square cut out of a picture, ready to be compared.</summary>
        private class Patch
        {
            public int R;
            public double[] V;
            public double Norm;
            public Patch(Gray g, double cx, double cy, int r, double scale)
            {
                R = r;
                int n = 2 * r + 1;
                V = new double[n * n];
                double sum = 0;
                for (int y = -r; y <= r; y++) for (int x = -r; x <= r; x++) sum += V[(y + r) * n + x + r] = g.At(cx + x * scale, cy + y * scale);
                sum /= V.Length;
                for (int i = 0; i < V.Length; i++) { V[i] -= sum; Norm += V[i] * V[i]; }
                Norm = Math.Sqrt(Norm);
            }

            /// <summary>How much a place looks like this patch: 1 is exactly the same, 0 is nothing alike. Brighter or darker makes no difference.</summary>
            public double Like(Gray g, int cx, int cy)
            {
                int n = 2 * R + 1;
                if (cx - R < 0 || cy - R < 0 || cx + R >= g.W || cy + R >= g.H) return LikeAtEdge(g, cx, cy);
                double sum = 0, sq = 0, dot = 0;
                byte[] p = g.P;
                for (int y = 0; y < n; y++)
                {
                    int i = (cy - R + y) * g.W + cx - R, j = y * n;
                    for (int x = 0; x < n; x++) { double v = p[i + x]; sum += v; sq += v * v; dot += v * V[j + x]; }
                }
                double var = sq - sum * sum / (n * n);
                return var < n * n * 2 || Norm < n ? 0 : dot / (Math.Sqrt(var) * Norm);
            }

            /// <summary>At the edge of the picture only the part that can be seen counts.</summary>
            private double LikeAtEdge(Gray g, int cx, int cy)
            {
                int n = 2 * R + 1, many = 0;
                double sum = 0, sq = 0, dot = 0, own = 0, ownSq = 0;
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        int px = cx - R + x, py = cy - R + y;
                        if (px < 0 || py < 0 || px >= g.W || py >= g.H) continue;
                        double v = g.P[py * g.W + px], t = V[y * n + x];
                        many++; sum += v; sq += v * v; dot += v * t; own += t; ownSq += t * t;
                    }
                if (many < n * n * 0.4) return 0;
                double var = sq - sum * sum / many, varT = ownSq - own * own / many;
                return var < many * 2 || varT < many * 0.5 ? 0 : (dot - sum * own / many) / Math.Sqrt(var * varT);
            }
        }

        private readonly int _r;
        private readonly Gray _start;
        private readonly double _sx, _sy;
        private Patch _first, _now, _nowHalf;
        private Patch _firstHalf;
        private double _scale = 1, _vx, _vy;
        public double X { get; private set; }
        public double Y { get; private set; }
        /// <summary>How sure it is, from 0 to 1.</summary>
        public double Sure { get; private set; }
        /// <summary>False when the thing can't be seen at the moment.</summary>
        public bool Sees { get; private set; }

        /// <param name="r">Half the size of the square around the spot.</param>
        public SpotFinder(Gray g, double x, double y, int r)
        {
            _start = g; _sx = X = x; _sy = Y = y; _r = r;
            _first = _now = new Patch(g, x, y, r, 1);
            _firstHalf = _nowHalf = new Patch(g.Half, x / 2, y / 2, r / 2, 1);
            Sure = 1; Sees = true;
        }

        /// <summary>
        /// True when there is something to hold on to. A wall in one color looks the same everywhere, and along a straight line nobody can tell
        /// one place from the next. It takes edges in more than one direction.
        /// </summary>
        public static bool IsClear(Gray g, double x, double y, int r)
        {
            double xx = 0, yy = 0, xy = 0;
            int n = 0;
            for (int j = -r; j <= r; j++)
                for (int i = -r; i <= r; i++)
                {
                    double px = x + i, py = y + j;
                    if (px < 1 || py < 1 || px >= g.W - 2 || py >= g.H - 2) continue;
                    double a = (g.At(px + 1, py) - g.At(px - 1, py)) / 2, b = (g.At(px, py + 1) - g.At(px, py - 1)) / 2;
                    xx += a * a; yy += b * b; xy += a * b; n++;
                }
            if (n < 50) return false;
            // The smaller of the two directions counts.
            return ((xx + yy) / 2 - Math.Sqrt((xx - yy) * (xx - yy) / 4 + xy * xy)) / n > 18;
        }

        private static double Best(Patch p, Gray g, double cx, double cy, int reach, double lean, out double bx, out double by)
        {
            int ox = (int)Math.Round(cx), oy = (int)Math.Round(cy), n = 2 * reach + 1;
            double[] like = new double[n * n];
            double best = -2;
            int at = 0;
            for (int y = -reach; y <= reach; y++)
                for (int x = -reach; x <= reach; x++)
                {
                    int px = ox + x, py = oy + y;
                    // Somebody can be half out of the picture, but not completely.
                    double s = px < 0 || py < 0 || px >= g.W || py >= g.H ? -1 : p.Like(g, px, py) - lean * Math.Sqrt(x * x + y * y);
                    int i = (y + reach) * n + x + reach;
                    like[i] = s;
                    if (s > best) { best = s; at = i; }
                }
            int bxi = at % n, byi = at / n;
            // Between two dots the best place is where a curve through the neighbors is highest.
            Func<double, double, double, double> top = (a, b, c) => { double d = a - 2 * b + c; return d >= -1e-9 ? 0 : Math.Max(-0.5, Math.Min(0.5, 0.5 * (a - c) / d)); };
            double fx = bxi > 0 && bxi < n - 1 ? top(like[at - 1], best, like[at + 1]) : 0, fy = byi > 0 && byi < n - 1 ? top(like[at - n], best, like[at + n]) : 0;
            bx = ox + bxi - reach + fx; by = oy + byi - reach + fy;
            return p.Like(g, ox + bxi - reach, oy + byi - reach);
        }

        /// <summary>Finds the spot in the next picture.</summary>
        public void Next(Gray g)
        {
            double x, y, hx, hy, guessX = Sees ? X + _vx : X, guessY = Sees ? Y + _vy : Y;
            if (!Sees) { Search(g); return; }
            // Roughly first, in a picture of half the size, and then exactly.
            double rough = Best(_nowHalf, g.Half, guessX / 2, guessY / 2, Math.Max(8, g.W / 40), 0.004, out hx, out hy);
            double like = Best(_now, g, hx * 2, hy * 2, 3, 0, out x, out y);
            // The look from the beginning, also a little bigger and smaller: people come closer and walk away.
            double best = -1, bx = x, by = y, bs = _scale;
            foreach (double s in new[] { _scale, _scale * 0.97, _scale * 1.03 })
            {
                if (s < 0.4 || s > 2.5) continue;
                double fx, fy, f = Best(new Patch(_start, _sx, _sy, _r, 1 / s), g, x, y, 3, 0, out fx, out fy);
                if (f > best + (s == _scale ? 0 : 0.004)) { best = f; bx = fx; by = fy; bs = s; }
            }
            if (best > 0.72 || best > like - 0.03 && best > 0.55) { x = bx; y = by; _scale = bs; like = Math.Max(like, best); }
            Sure = like;
            if (like < 0.5) { Sees = false; _vx = _vy = 0; return; }
            _vx = 0.5 * _vx + 0.5 * (x - X); _vy = 0.5 * _vy + 0.5 * (y - Y);
            X = Math.Max(0, Math.Min(g.W - 1, x)); Y = Math.Max(0, Math.Min(g.H - 1, y));
            // What it looks like now, but only when it is sure. Otherwise it would learn how something else looks that is in front of it.
            if (like > 0.8) { _now = new Patch(g, X, Y, _r, 1); _nowHalf = new Patch(g.Half, X / 2, Y / 2, _r / 2, 1); }
        }

        /// <summary>True when nothing else in the picture looks nearly as much like it.</summary>
        private static bool Alone(Patch p, Gray g, double x, double y, double like)
        {
            double next = 0;
            for (int j = p.R; j < g.H - p.R; j += 2)
                for (int i = p.R; i < g.W - p.R; i += 2)
                    if (Math.Abs(i - x) > p.R * 0.8 || Math.Abs(j - y) > p.R * 0.8) next = Math.Max(next, p.Like(g, i, j));
            return like - next > 0.18;
        }

        /// <summary>It was gone, for example behind a tree or after a cut. It counts as found again only when it looks very much the same.</summary>
        private void Search(Gray g)
        {
            double hx, hy, x, y;
            foreach (Patch[] p in new[] { new[] { _nowHalf, _now }, new[] { _firstHalf, _first } })
            {
                double rough = Best(p[0], g.Half, X / 2, Y / 2, Math.Max(20, g.W / 12), 0.002, out hx, out hy);
                double like = Best(p[1], g, hx * 2, hy * 2, 3, 0, out x, out y);
                Sure = like;
                if (like < 0.6 || like < 0.78 && !Alone(p[0], g.Half, hx, hy, rough)) continue;
                X = x; Y = y; Sees = true;
                return;
            }
        }
    }
}