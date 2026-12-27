using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>One speaker of the "Color Crew" preset.</summary>
    public class CrewPerson
    {
        public string Name;
        public Color Color;
        /// <summary>The height this person's lines normally have: 0 is the bottom, 2 the top.</summary>
        public int Home;
        public string StyleName { get { return "Crew " + Name; } }
    }

    /// <summary>
    /// The look of the subtitles on Dream's Minecraft videos, measured from the caption track of "Minecraft Speedrunner VS 6 Hunters FINALE REMATCH":
    /// one color per person, YouTube's normal dark box, no outline, and words that start dark and light up when they are said.
    /// People who talk at the same time are shown at three heights.
    /// </summary>
    public static class CrewPreset
    {
        public const string Name = "Color Crew";
        /// <summary>His lines stay for about a second after the last word, unless the next line comes first.</summary>
        public const int StayMs = 1000;

        public static readonly CrewPerson[] People =
        {
            Make("green", 0x99FF33, 0), Make("blue", 0x33B5FF, 0), Make("white", 0xFFFFFF, 0), Make("orange", 0xFF6000, 1),
            Make("pink", 0xFFC0C0, 1), Make("red", 0xCC1A00, 2), Make("gold", 0xC9980B, 2),
            // These are in the list behind the plus. They were picked to be far away from each other and from the ones above.
            Make("purple", 0xC653FF, 1), Make("yellow", 0xFFE600, 0), Make("aqua", 0x00E5D0, 0), Make("rose", 0xFF4FA3, 1), Make("royal", 0x4C7DFF, 2), Make("lavender", 0xC9B8FF, 1), Make("brown", 0xB5764A, 2)
        };
        /// <summary>How many of them have a dot of their own under the list.</summary>
        public const int InRow = 7;
        private static readonly int[] Order = { 0, 3, 1, 5, 4, 2, 6, 9, 7, 8, 10, 11, 13, 12 };

        /// <summary>The color of person number n. The first ones get colors that are easy to tell apart and rows of their own.</summary>
        public static CrewPerson Auto(int n) { return People[Order[Math.Max(0, n) % Order.Length]]; }

        // The middle of each row, as a part of the video height. YouTube counts these as 91, 82 and 73.
        private static readonly double[] Heights = { 0.8936, 0.8072, 0.7208 };

        private static CrewPerson Make(string name, int rgb, int home)
        {
            return new CrewPerson { Name = name, Color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb), Home = home };
        }

        /// <summary>Up to version 2.2.1 the looks were called "Dream green" and so on. This is what such a look is called now, and any other name stays.</summary>
        public static string NewName(string name)
        {
            const string Old = "Dream ";
            if (name == null || !name.StartsWith(Old, StringComparison.Ordinal)) return name;
            string rest = name.Substring(Old.Length);
            return People.Any(p => rest == p.Name || rest.StartsWith(p.Name + " + ", StringComparison.Ordinal)) ? "Crew " + rest : name;
        }

        /// <summary>Gives the looks in an old file their new names. Nothing that people see changes.</summary>
        public static void Renew(SubDoc doc)
        {
            foreach (SubStyle st in doc.Styles.ToList())
            {
                string old = st.Name, now = NewName(old);
                if (now == old) continue;
                SubStyle there = doc.Styles.FirstOrDefault(s => s.Name == now);
                // A file with both of them keeps both, when they don't look the same.
                if (there != null && (there.Primary != st.Primary || there.Size != st.Size || there.HasBox != st.HasBox || there.Font != st.Font)) continue;
                if (there != null) doc.Styles.Remove(st); else st.Name = now;
                foreach (SubLine l in doc.Lines)
                {
                    if (l.Style == old) l.Style = now;
                    if (l.Text.Contains("\\r" + old)) l.Text = l.Text.Replace("\\r" + old, "\\r" + now);
                }
            }
        }

        /// <summary>The person a style belongs to, or null for any other style.</summary>
        public static CrewPerson PersonOf(SubStyle st)
        {
            string name = NewName(st.Name);
            return People.FirstOrDefault(p => name == p.StyleName || name.StartsWith(p.StyleName + " + ", StringComparison.Ordinal));
        }

        /// <summary>
        /// How bright a word must be at least, before it lights up. The box is a little see-through: on a bright video it is gray, and on a dark one black.
        /// From here on a word can be read on both.
        /// </summary>
        private const double Enough = 0.165;
        /// <summary>Below this a word is nearly gone, so "Fix" offers to repair it.</summary>
        private const double TooDark = 0.125;

        /// <summary>The color of words that haven't been said yet: darker than the others, but never so dark that nobody can read along.</summary>
        public static Color Dark(Color c)
        {
            Color dark = PlainDark(c), r = dark;
            for (double k = 0.02; k <= 1 && Light(r) < Enough; k += 0.02)
                r = Color.FromRgb((byte)Math.Round(dark.R + (208 - dark.R) * k), (byte)Math.Round(dark.G + (208 - dark.G) * k), (byte)Math.Round(dark.B + (208 - dark.B) * k));
            return r;
        }

        /// <summary>What it was up to version 2.2.0, and what Dream's own subtitles have. Files from then are full of it.</summary>
        private static Color PlainDark(Color c)
        {
            return Color.FromRgb((byte)Math.Round(c.R * 0.55), (byte)Math.Round(c.G * 0.55), (byte)Math.Round(c.B * 0.55));
        }

        /// <summary>True when the app made this dark color for that text color. Anything else was picked by hand.</summary>
        public static bool IsDarkOf(Color dark, Color c) { return dark == Dark(c) || dark == PlainDark(c); }

        /// <summary>How bright a color looks, from 0 to 1, as web pages measure it.</summary>
        private static double Light(Color c)
        {
            Func<byte, double> f = v => { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); };
            return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
        }

        /// <summary>True for karaoke whose words can hardly be seen before they light up. On a bright box dark words are fine.</summary>
        public static bool IsTooDark(RichLine r, SubStyle st)
        {
            if (r.Karaoke != KaraokeMode.Highlight && r.Karaoke != KaraokeMode.Glitch) return false;
            if (st.HasBox && Light(r.Runs.Count > 0 ? r.Runs[0].Box ?? st.BoxColor : st.BoxColor) > 0.2) return false;
            return Light(r.Unsung) < TooDark;
        }

        /// <summary>Gives such a line words that can be read. They still light up in the same color as before.</summary>
        public static void Brighten(RichLine r, SubStyle st)
        {
            RunFmt first = r.Runs.FirstOrDefault(x => x.T.Trim().Length > 0);
            r.Unsung = Dark(first != null ? first.Text ?? st.Primary : st.Primary);
        }

        /// <summary>Finds the person's style, or makes it. It is only added to a file when it is used.</summary>
        public static SubStyle StyleFor(SubDoc doc, CrewPerson who)
        {
            SubStyle st = doc.Styles.FirstOrDefault(s => s.Name == who.StyleName);
            if (st != null) return st;
            // YouTube turns 97.5% into the "90" that his subtitles have.
            st = new SubStyle { Name = who.StyleName, Primary = who.Color, Size = Math.Round(doc.BaseStyle.Size * 0.975, 2), Auto = true };
            st.SetLook(EdgeType.None, Colors.Black, true, SubStyle.DefaultBox);
            doc.Styles.Add(st);
            return st;
        }

        /// <summary>
        /// Gives lines the look of one person. "words" is the word effect. Null means: karaoke for a line that is new to this look,
        /// and no change for one that already has it, so karaoke that was switched off stays off.
        /// Returns how many lines have codes that can't be rewritten and were left alone.
        /// </summary>
        public static int Apply(SubDoc doc, IEnumerable<SubLine> lines, CrewPerson who, KaraokeMode? words)
        {
            int skipped = 0;
            foreach (SubLine l in lines.ToList())
            {
                SubStyle old = l.StyleObject;
                RichLine r = RichLine.Parse(l.Text, old, l.Duration);
                if (r.Advanced || r.HasMove) { skipped++; continue; }
                SubStyle st = StyleFor(doc, who);
                Presets.TakeOff(r, old);
                foreach (RunFmt run in r.Runs)
                {
                    run.Text = run.Edge = run.Box = null;
                    run.Font = null;
                    run.Size = null;
                    if (run.B == st.Bold) run.B = null;
                }
                r.ShiftTo = null;
                r.Chroma = false;
                r.FadeIn = r.FadeOut = 0;
                r.Karaoke = words ?? (PersonOf(old) != null ? r.Karaoke : KaraokeMode.Highlight);
                r.Unsung = Dark(st.Primary);
                // A subtitle that follows somebody stays where it is, next to them.
                if (!Track.Has(l))
                {
                    r.Align = 5;
                    r.PosX = Math.Round(doc.ResX * 0.5, 1);
                    r.PosY = Math.Round(doc.ResY * Heights[who.Home], 1);
                }
                l.Style = st.Name;
                l.Text = r.ToAss(st, l.Duration);
            }
            Arrange(doc);
            return skipped;
        }

        private static readonly Regex PosRegex = new Regex(@"\\pos\([^,\)]*,\s*([\d\.]+)\s*\)");

        private class Placed { public SubLine Line; public int Row; }

        /// <summary>
        /// Puts every line of this look in its person's own row, or in another one when somebody else is already talking there.
        /// Lines that were dragged somewhere else on the video stay where they are.
        /// </summary>
        public static void Arrange(SubDoc doc)
        {
            List<Placed> placed = new List<Placed>(), free = new List<Placed>();
            foreach (SubLine l in doc.Lines.Where(x => !x.IsComment).OrderBy(x => x.Start))
            {
                Match pos = PosRegex.Match(l.Text);
                if (Track.Has(l)) continue;
                CrewPerson who = pos.Success ? PersonOf(l.StyleObject) : null;
                double y = pos.Success ? Util.ParseNum(pos.Groups[1].Value, 0) / doc.ResY : 0;
                Placed p = new Placed { Line = l, Row = RowOf(doc, l) };
                (who != null && Heights.Any(h => Math.Abs(h - y) < 0.002) ? free : placed).Add(p);
            }
            foreach (Placed p in free)
            {
                bool[] busy = new bool[Heights.Length];
                foreach (Placed o in placed)
                    if (o.Row >= 0 && o.Line.Start < p.Line.End && o.Line.End > p.Line.Start) busy[o.Row] = true;
                int home = PersonOf(p.Line.StyleObject).Home, row = new[] { home, 0, 1, 2 }.Where(n => !busy[n]).DefaultIfEmpty(home).First();
                if (row != p.Row)
                {
                    Group y = PosRegex.Match(p.Line.Text).Groups[1];
                    p.Line.Text = p.Line.Text.Substring(0, y.Index) + Util.Num(Math.Round(doc.ResY * Heights[row], 1)) + p.Line.Text.Substring(y.Index + y.Length);
                    p.Row = row;
                }
                placed.Add(p);
            }
        }

        /// <summary>True for a subtitle that is still in the row that this look has given it.</summary>
        public static bool SitsInRow(SubDoc doc, SubLine l)
        {
            Match pos = PosRegex.Match(l.Text);
            return pos.Success && PersonOf(l.StyleObject) != null && l.Text.Contains("pos(" + Util.Num(Math.Round(doc.ResX * 0.5, 1)) + ",") && Heights.Any(h => Math.Abs(h - Util.ParseNum(pos.Groups[1].Value, 0) / doc.ResY) < 0.002);
        }

        private static int RowOf(SubDoc doc, SubLine l)
        {
            Match pos = PosRegex.Match(l.Text);
            if (pos.Success)
            {
                double y = Util.ParseNum(pos.Groups[1].Value, 0) / doc.ResY;
                return Array.FindIndex(Heights, h => Math.Abs(h - y) < 0.045);
            }
            // A normal line sits at the bottom, unless it was moved with the position grid.
            Match an = Regex.Match(l.Text, @"\\an(\d)");
            int align = an.Success ? Util.ParseInt(an.Groups[1].Value, 2) : l.StyleObject.Alignment;
            return align <= 3 ? 0 : -1;
        }
    }
}
