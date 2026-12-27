using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>Somebody in the video, with the color that most of their subtitles have.</summary>
    public class Speaker
    {
        /// <summary>The name, or null for a color that belongs to nobody with a name.</summary>
        public string Name;
        public Color Color;
        public List<SubLine> Lines = new List<SubLine>();
        /// <summary>A color that everybody can tell apart from the others, or null when the old one is fine.</summary>
        public CrewPerson Better;
        /// <summary>The people whose color looks the same to colorblind people.</summary>
        public List<Speaker> SameAs = new List<Speaker>();
        public string Title { get { return Name ?? ColorSight.NameOf(Color); } }
    }

    /// <summary>
    /// How people see colors who can't tell red and green apart. That is about 1 in 12 boys and men, and 1 in 200 girls and women.
    /// The numbers are from Machado, Oliveira and Fernandes, "A Physiologically-based Model for Simulation of Color Vision Deficiency" (2009).
    /// </summary>
    public static class ColorSight
    {
        public enum Kind { Everybody, NoGreen, NoRed }

        private static readonly double[] NoGreen = { 0.367322, 0.860646, -0.227968, 0.280085, 0.672501, 0.047413, -0.011820, 0.042940, 0.968881 };
        private static readonly double[] NoRed = { 0.152286, 1.052583, -0.204868, 0.114503, 0.786281, 0.099216, -0.003882, -0.048116, 1.051998 };

        /// <summary>Colors that are closer than this are easy to mix up in a subtitle that is gone after two seconds.</summary>
        public const double Enough = 13;

        private static double Line(byte v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        private static byte Back(double x) { x = Math.Max(0, Math.Min(1, x)); return (byte)Math.Round(255 * (x <= 0.0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055)); }

        /// <summary>What a color looks like to them.</summary>
        public static Color See(Color c, Kind who)
        {
            if (who == Kind.Everybody) return c;
            double[] m = who == Kind.NoGreen ? NoGreen : NoRed;
            double r = Line(c.R), g = Line(c.G), b = Line(c.B);
            return Color.FromArgb(c.A, Back(m[0] * r + m[1] * g + m[2] * b), Back(m[3] * r + m[4] * g + m[5] * b), Back(m[6] * r + m[7] * g + m[8] * b));
        }

        private static double[] Lab(Color c)
        {
            double r = Line(c.R), g = Line(c.G), b = Line(c.B);
            Func<double, double> f = t => t > 0.008856 ? Math.Pow(t, 1 / 3.0) : 7.787 * t + 16 / 116.0;
            double x = f((0.4124564 * r + 0.3575761 * g + 0.1804375 * b) / 0.95047), y = f(0.2126729 * r + 0.7151522 * g + 0.0721750 * b), z = f((0.0193339 * r + 0.1191920 * g + 0.9503041 * b) / 1.08883);
            return new[] { 116 * y - 16, 500 * (x - y), 200 * (y - z) };
        }

        /// <summary>How different two colors look, as CIEDE2000 counts it. 0 is the same, 2 is hard to see, and black and white are 100 apart.</summary>
        public static double Apart(Color one, Color two) { return Apart(Lab(one), Lab(two)); }

        public static double Apart(double[] p, double[] q)
        {
            double rad = Math.PI / 180, c1 = Math.Sqrt(p[1] * p[1] + p[2] * p[2]), c2 = Math.Sqrt(q[1] * q[1] + q[2] * q[2]), m7 = Math.Pow((c1 + c2) / 2, 7);
            double k = 0.5 * (1 - Math.Sqrt(m7 / (m7 + 6103515625.0))), a1 = p[1] * (1 + k), a2 = q[1] * (1 + k);
            c1 = Math.Sqrt(a1 * a1 + p[2] * p[2]); c2 = Math.Sqrt(a2 * a2 + q[2] * q[2]);
            Func<double, double, double> angle = (b, a) => { if (a == 0 && b == 0) return 0; double h = Math.Atan2(b, a) / rad; return h < 0 ? h + 360 : h; };
            double h1 = angle(p[2], a1), h2 = angle(q[2], a2), dl = q[0] - p[0], dc = c2 - c1, dh = c1 * c2 == 0 ? 0 : h2 - h1;
            if (dh > 180) dh -= 360; else if (dh < -180) dh += 360;
            double dH = 2 * Math.Sqrt(c1 * c2) * Math.Sin(dh / 2 * rad), l = (p[0] + q[0]) / 2, c = (c1 + c2) / 2, hm = h1 + h2;
            if (c1 * c2 != 0) hm = Math.Abs(h1 - h2) <= 180 ? hm / 2 : hm < 360 ? (hm + 360) / 2 : (hm - 360) / 2;
            double t = 1 - 0.17 * Math.Cos((hm - 30) * rad) + 0.24 * Math.Cos(2 * hm * rad) + 0.32 * Math.Cos((3 * hm + 6) * rad) - 0.20 * Math.Cos((4 * hm - 63) * rad), c7 = Math.Pow(c, 7);
            double sl = 1 + 0.015 * (l - 50) * (l - 50) / Math.Sqrt(20 + (l - 50) * (l - 50)), sc = 1 + 0.045 * c, sh = 1 + 0.015 * c * t;
            double turn = -2 * Math.Sqrt(c7 / (c7 + 6103515625.0)) * Math.Sin(60 * Math.Exp(-Math.Pow((hm - 275) / 25, 2)) * rad);
            return Math.Sqrt(Math.Pow(dl / sl, 2) + Math.Pow(dc / sc, 2) + Math.Pow(dH / sh, 2) + turn * (dc / sc) * (dH / sh));
        }

        /// <summary>How different two colors look to the one who sees them worst.</summary>
        public static double ApartForAll(Color a, Color b)
        {
            return new[] { Kind.Everybody, Kind.NoGreen, Kind.NoRed }.Min(k => Apart(See(a, k), See(b, k)));
        }

        /// <summary>True for two colors that most people can tell apart, but colorblind people can't.</summary>
        public static bool MixedUp(Color a, Color b) { return Apart(a, b) >= Enough && ApartForAll(a, b) < Enough; }

        // ---------------------------------------------------------------- The people of a file

        /// <summary>Everybody with a color, the ones who talk the most first. Subtitles without a name count by their color.</summary>
        public static List<Speaker> People(SubDoc doc)
        {
            List<KeyValuePair<SubLine, Color>> all = new List<KeyValuePair<SubLine, Color>>();
            foreach (SubLine l in doc.Lines.Where(x => !x.IsComment && x.Style != SoundWords.StyleName))
            {
                RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                RunFmt first = r.Advanced ? null : r.Runs.FirstOrDefault(x => x.T.Any(char.IsLetterOrDigit));
                if (first == null) continue;
                Color c = first.Text ?? l.StyleObject.Primary;
                all.Add(new KeyValuePair<SubLine, Color>(l, Color.FromRgb(c.R, c.G, c.B)));
            }
            List<Speaker> found = new List<Speaker>();
            foreach (IGrouping<string, KeyValuePair<SubLine, Color>> g in all.Where(p => Names.Of(p.Key) != null).GroupBy(p => Names.Of(p.Key), StringComparer.CurrentCultureIgnoreCase))
            {
                // One word in another color doesn't make somebody another person.
                Color most = g.GroupBy(p => p.Value).OrderByDescending(x => x.Count()).First().Key;
                found.Add(new Speaker { Name = g.Key, Color = most, Lines = g.Where(p => p.Value == most).Select(p => p.Key).ToList() });
            }
            List<KeyValuePair<SubLine, Color>> rest = all.Where(p => Names.Of(p.Key) == null).ToList();
            foreach (IGrouping<Color, KeyValuePair<SubLine, Color>> g in rest.GroupBy(p => p.Value).Where(g => g.Count() > 1 && g.Count() * 20 >= rest.Count))
                if (!found.Any(f => f.Color == g.Key)) found.Add(new Speaker { Color = g.Key, Lines = g.Select(p => p.Key).ToList() });
            return found.OrderByDescending(f => f.Lines.Count).ToList();
        }

        /// <summary>Finds the people who look the same to colorblind people. Whoever talks the most keeps their color, and the others get a better one.</summary>
        public static List<Speaker> Check(SubDoc doc)
        {
            List<Speaker> all = People(doc);
            for (int i = 0; i < all.Count; i++)
                for (int k = i + 1; k < all.Count; k++)
                    if (MixedUp(all[i].Color, all[k].Color)) { all[i].SameAs.Add(all[k]); all[k].SameAs.Add(all[i]); }
            List<Color> kept = all.Where(p => p.SameAs.Count == 0).Select(p => p.Color).ToList();
            foreach (Speaker p in all.Where(p => p.SameAs.Count > 0))
            {
                if (kept.All(c => !MixedUp(c, p.Color))) { kept.Add(p.Color); continue; }
                // The color that is farthest from all the others. With very many people there may be none that is far enough, but a better one helps too.
                Func<Color, double> worst = c => kept.Min(o => ApartForAll(o, c));
                CrewPerson best = CrewPreset.People.Where(c => !kept.Contains(c.Color)).OrderByDescending(c => Math.Min(worst(c.Color), Enough * 1.6)).ThenBy(c => Apart(c.Color, p.Color)).FirstOrDefault();
                if (best != null && worst(best.Color) > worst(p.Color) + 2) { p.Better = best; kept.Add(best.Color); }
                else kept.Add(p.Color);
            }
            return all;
        }

        // ---------------------------------------------------------------- Colors as words and pictures

        private static readonly object[][] Known =
        {
            new object[] { "red", 0xE02020, "\U0001F534", "\u2764\uFE0F", "\U0001F7E5" }, new object[] { "orange", 0xFF7A1A, "\U0001F7E0", "\U0001F9E1", "\U0001F7E7" }, new object[] { "yellow", 0xFFE100, "\U0001F7E1", "\U0001F49B", "\U0001F7E8" },
            new object[] { "green", 0x4CC82E, "\U0001F7E2", "\U0001F49A", "\U0001F7E9" }, new object[] { "blue", 0x2F8DFF, "\U0001F535", "\U0001F499", "\U0001F7E6" }, new object[] { "purple", 0xA64DFF, "\U0001F7E3", "\U0001F49C", "\U0001F7EA" },
            new object[] { "brown", 0x9A6238, "\U0001F7E4", "\U0001F90E", "\U0001F7EB" }, new object[] { "white", 0xFFFFFF, "\u26AA", "\U0001F90D", "\u2B1C" }, new object[] { "black", 0x101010, "\u26AB", "\U0001F5A4", "\u2B1B" },
            new object[] { "pink", 0xFF7DB8, "\U0001F338", "\U0001F497", "\U0001F43D" }, new object[] { "aqua", 0x20E0D8, "\U0001F42C", "\U0001F9CA", "\U0001F48E" }, new object[] { "gray", 0x909090, "\U0001F418", "\U0001F42D", "\U0001F311" }
        };

        private static object[] Nearest(Color c)
        {
            return Known.OrderBy(k => Apart(c, Color.FromRgb((byte)((int)k[1] >> 16), (byte)((int)k[1] >> 8), (byte)(int)k[1]))).First();
        }

        public static string NameOf(Color c)
        {
            CrewPerson crew = CrewPreset.People.FirstOrDefault(p => p.Color == c);
            return crew != null ? crew.Name : (string)Nearest(c)[0];
        }

        /// <summary>A little colored picture for every color, and never the same one twice.</summary>
        public static List<string> Dots(IEnumerable<Color> colors)
        {
            List<string> all = new List<string>();
            foreach (Color c in colors)
            {
                object[] k = Nearest(c);
                all.Add(k.Skip(2).Cast<string>().FirstOrDefault(d => !all.Contains(d)) ?? (string)k[2]);
            }
            return all;
        }
    }
}
