using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Xml;
using YTSubConverter.Shared;
using YTSubConverter.Shared.Formats;

namespace YTColorSubtitles
{
    /// <summary>
    /// Cuts a subtitle that follows something into many short ones, each at its own place.
    /// A place in a YouTube file is a whole percent, which is a visible jump for something slow. YouTube centers a row again when there is a tiny
    /// space next to its words, so such spaces move the words by a twelfth of that, and a bigger letter that nobody can see pushes them down
    /// a little. All numbers were measured on YouTube's player on 27 December 2026.
    /// </summary>
    public static class Follower
    {
        private const double StepMs = 1000.0 / 30;
        /// <summary>YouTube puts 0 to 100 between 2% and 98% of the picture.</summary>
        private const double First = 2, One = 0.96;
        /// <summary>The height of a letter box as a part of the height of the picture, in percent.</summary>
        private const double Em = 4.61;
        /// <summary>How wide YouTube's thinnest space is, and how much of a letter is above and below its line.</summary>
        private const double Hair = 0.06, Above = 0.927, Below = 0.244;
        private const char HairSpace = (char)0x200A, Nothing = (char)0x200B;
        private const double Biggest = 1.5;

        private static void Steps<T>(double from, double to, Func<double, T> place, Func<T, T, bool> same, Action<double, double, T> cut)
        {
            T last = default(T);
            double since = from;
            bool any = false;
            for (double at = from; at < to; at += StepMs)
            {
                T p = place(Math.Min(to, at + StepMs / 2));
                if (any && !same(p, last)) { cut(since, at, last); since = at; }
                last = p;
                any = true;
            }
            if (any) cut(since, to, last);
        }

        /// <summary>Keeps all the words inside of the picture. Somebody can walk out of it, and what they say should still be there to read.</summary>
        private static double[] Inside(double x, double y, int column, int row, string text, double scale, Size size)
        {
            string[] rows = text.Replace(Nothing.ToString(), "").Trim().Split((char)10);
            // Letters are about half as wide as they are high.
            double w = Math.Min(94, rows.Max(r => r.Trim().Length) * Em * 0.5 * scale * size.Height / size.Width + 1.5), h = Math.Min(94, rows.Length * Em * 1.17 * scale);
            Func<double, double, int, double> keep = (v, much, side) => Math.Max(2 + much * side / 2, Math.Min(98 - much * (2 - side) / 2, v));
            return new[] { keep(x, w, column), keep(y, h, row) };
        }

        // ---------------------------------------------------------------- The preview

        /// <summary>The preview in this app can put things anywhere.</summary>
        public static List<Line> Move(Line line, Track way, Size size)
        {
            double from = (line.Start - SubtitleDocument.TimeBase).TotalMilliseconds, to = (line.End - SubtitleDocument.TimeBase).TotalMilliseconds;
            double[] home = HomeOf(line, size);
            List<Line> all = new List<Line>();
            string text = string.Concat(line.Sections.Select(s => s.Text ?? ""));
            double scale = line.Sections.Count == 0 ? 1 : Math.Max(0.75, line.Sections.Max(s => s.Scale));
            Steps(from, to, at => { double[] a = way.Away(at), p = Inside(home[0] + a[0], home[1] + a[1], (int)line.AnchorPoint % 3, (int)line.AnchorPoint / 3, text, scale, size); return new PointF((float)Math.Round(p[0], 2), (float)Math.Round(p[1], 2)); }, (p, q) => p == q, (a, b, p) =>
            {
                Line l = (Line)line.Clone();
                l.Start = SubtitleDocument.TimeBase.AddMilliseconds(a);
                l.End = SubtitleDocument.TimeBase.AddMilliseconds(b);
                l.Position = new PointF(p.X / 100 * size.Width, p.Y / 100 * size.Height);
                // Words that light up later do that at the same time as before.
                TimeSpan gone = l.Start - line.Start;
                foreach (Section s in l.Sections) s.StartOffset = s.StartOffset > gone ? s.StartOffset - gone : TimeSpan.Zero;
                all.Add(l);
            });
            return all;
        }

        private static double[] HomeOf(Line line, Size size)
        {
            double[] edge = { 2, 50, 98 };
            return line.Position == null ? new[] { edge[(int)line.AnchorPoint % 3], edge[(int)line.AnchorPoint / 3] } : new[] { line.Position.Value.X / size.Width * 100.0, line.Position.Value.Y / size.Height * 100.0 };
        }

        // ---------------------------------------------------------------- The file for YouTube

        /// <summary>One place, as a YouTube file can say it.</summary>
        private struct Place
        {
            public int X, Y, Spaces;
            /// <summary>The size of the invisible letter, or 0.</summary>
            public int Big;
            public bool Same(Place o) { return X == o.X && Y == o.Y && Spaces == o.Spaces && Big == o.Big; }
        }

        private static double Num(XmlElement e, string name, double normal) { return e != null && e.HasAttribute(name) ? Util.ParseNum(e.GetAttribute(name), normal) : normal; }

        /// <summary>Puts a finished subtitle into another finished file, cut into its places.</summary>
        /// <param name="line">The subtitle before it was finished. It knows its place exactly, and the file only in whole steps.</param>
        public static void Add(XmlDocument file, XmlDocument one, Line line, Track way, Size size)
        {
            XmlElement head = (XmlElement)file.DocumentElement.SelectSingleNode("head"), body = (XmlElement)file.DocumentElement.SelectSingleNode("body");
            XmlElement from = (XmlElement)one.DocumentElement.SelectSingleNode("head");
            // The looks come along with new numbers.
            Dictionary<string, Dictionary<string, XmlElement>> looks = new Dictionary<string, Dictionary<string, XmlElement>>();
            foreach (string kind in new[] { "ws", "pen" })
            {
                int next = Free(head, kind);
                looks[kind] = new Dictionary<string, XmlElement>();
                foreach (XmlElement e in from.SelectNodes(kind))
                {
                    XmlElement n = (XmlElement)file.ImportNode(e, true);
                    looks[kind][e.GetAttribute("id")] = n;
                    n.SetAttribute("id", (next++).ToString(Util.Inv));
                    head.AppendChild(n);
                }
            }
            Dictionary<string, XmlElement> places = from.SelectNodes("wp").Cast<XmlElement>().ToDictionary(e => e.GetAttribute("id")), made = new Dictionary<string, XmlElement>();
            int place = Free(head, "wp"), pen = Free(head, "pen");
            Func<string, XmlElement, Action<XmlElement>, XmlElement> make = (key, like, change) =>
            {
                XmlElement n;
                if (made.TryGetValue(key, out n)) return n;
                n = like == null ? file.CreateElement("wp") : (XmlElement)like.Clone();
                n.SetAttribute("id", (like == null ? place++ : pen++).ToString(Util.Inv));
                change(n);
                head.AppendChild(n);
                return made[key] = n;
            };
            double[] home = HomeOf(line, size);
            // An effect like shaking has many places of its own. Then only the way is added to them.
            bool still = one.DocumentElement.SelectNodes("body/p").Cast<XmlElement>().Select(p => p.GetAttribute("wp")).Distinct().Count() == 1;
            bool wide = size.Width > size.Height;

            foreach (XmlElement p in one.DocumentElement.SelectNodes("body/p"))
            {
                XmlElement wp;
                places.TryGetValue(p.GetAttribute("wp"), out wp);
                double start = Num(p, "t", 0), length = Num(p, "d", 0);
                int anchor = (int)Num(wp, "ap", 7), column = anchor % 3, row = anchor / 3;
                double x = still ? home[0] : First + One * Num(wp, "ah", 50), y = still ? home[1] : First + One * Num(wp, "av", 100);
                // The size of the biggest letters that can be seen.
                List<XmlElement> seen = p.ChildNodes.Cast<XmlNode>().OfType<XmlElement>().Where(s => s.InnerText.Any(c => c != Nothing && !char.IsWhiteSpace(c))).ToList();
                XmlElement first = seen.Select(s => PenOf(looks["pen"], s, p)).FirstOrDefault(e => e != null) ?? looks["pen"].Values.FirstOrDefault();
                double scale = seen.Select(s => Math.Max(0.75, 1 + (Num(PenOf(looks["pen"], s, p), "sz", 100) / 100 - 1) / 4)).DefaultIfEmpty(1).Max();
                bool rows = p.InnerText.Contains("\n");
                double[] before = null;
                Steps(start, start + length, at =>
                {
                    double[] a = way.Away(at), q = Inside(x + a[0], y + a[1], column, row, p.InnerText, scale, size);
                    // What moves fast looks smooth with whole steps too, and the file stays smaller.
                    bool slow = before == null || Math.Abs(a[0] - before[0]) + Math.Abs(a[1] - before[1]) < 0.7;
                    before = a;
                    // On an upright video YouTube's letters have another size, and nobody has measured that. There it only takes whole steps.
                    return Snap(q[0], q[1], column, row, scale, wide && slow && first != null, wide && slow && !rows && first != null, size);
                }, (a, b) => a.Same(b), (a, b, at) =>
                {
                    long t = (long)Math.Round(a), end = (long)Math.Round(b);
                    if (end <= t) return;
                    XmlElement n = (XmlElement)file.ImportNode(p, true);
                    n.SetAttribute("t", t.ToString(Util.Inv));
                    n.SetAttribute("d", (end - t).ToString(Util.Inv));
                    n.SetAttribute("wp", make(anchor + " " + at.X + " " + at.Y, null, e => { e.SetAttribute("ap", anchor.ToString(Util.Inv)); e.SetAttribute("ah", at.X.ToString(Util.Inv)); e.SetAttribute("av", at.Y.ToString(Util.Inv)); }).GetAttribute("id"));
                    if (n.HasAttribute("ws")) n.SetAttribute("ws", looks["ws"][n.GetAttribute("ws")].GetAttribute("id"));
                    if (n.HasAttribute("p")) n.SetAttribute("p", looks["pen"][n.GetAttribute("p")].GetAttribute("id"));
                    foreach (XmlElement s in n.ChildNodes.Cast<XmlNode>().OfType<XmlElement>().ToList())
                    {
                        if (s.HasAttribute("p")) s.SetAttribute("p", looks["pen"][s.GetAttribute("p")].GetAttribute("id"));
                        // Words that light up later do that at the same time as before.
                        double later = Num(s, "t", 0) - (t - start);
                        if (later > 0) s.SetAttribute("t", ((long)Math.Round(later)).ToString(Util.Inv)); else s.RemoveAttribute("t");
                    }
                    Action<XmlElement> unseen = e => { e.SetAttribute("fo", "0"); e.SetAttribute("bo", "0"); foreach (string no in new[] { "et", "ec", "u", "bc" }) e.RemoveAttribute(no); };
                    if (at.Spaces != 0)
                        Pad(n, column == 2 || column == 1 && at.Spaces < 0, () => Piece(file, make("bare " + first.GetAttribute("id"), first, unseen), new string(HairSpace, Math.Abs(at.Spaces))));
                    if (at.Big > 0) n.PrependChild(Piece(file, make("big " + first.GetAttribute("id") + " " + at.Big, first, e => { unseen(e); e.SetAttribute("sz", at.Big.ToString(Util.Inv)); }), Nothing.ToString()));
                    body.AppendChild(n);
                });
            }
        }

        private static int Free(XmlElement head, string kind) { return head.SelectNodes(kind).Cast<XmlElement>().Select(e => (int)Num(e, "id", 0)).DefaultIfEmpty(-1).Max() + 1; }

        private static XmlElement PenOf(Dictionary<string, XmlElement> pens, XmlElement s, XmlElement p)
        {
            XmlElement e;
            return pens.TryGetValue(s.HasAttribute("p") ? s.GetAttribute("p") : p.GetAttribute("p"), out e) ? e : null;
        }

        private static XmlElement Piece(XmlDocument file, XmlElement pen, string text)
        {
            XmlElement s = file.CreateElement("s");
            s.SetAttribute("p", pen.GetAttribute("id"));
            s.InnerText = text;
            return s;
        }

        /// <summary>Puts spaces in front of or behind every row.</summary>
        private static void Pad(XmlElement p, bool behind, Func<XmlElement> spaces)
        {
            foreach (XmlNode c in p.ChildNodes.Cast<XmlNode>().ToList())
            {
                string text = c.InnerText;
                if (!text.Contains("\n")) continue;
                string[] parts = text.Split('\n');
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = (behind && i > 0 ? "\n" : "") + parts[i] + (!behind && i < parts.Length - 1 ? "\n" : "");
                    if (i > 0) p.InsertBefore(spaces(), c);
                    if (part.Length == 0) continue;
                    XmlNode n = c.CloneNode(true);
                    if (n is XmlElement) ((XmlElement)n).InnerText = part; else n.Value = part;
                    p.InsertBefore(n, c);
                }
                p.RemoveChild(c);
            }
            if (behind) p.AppendChild(spaces()); else p.PrependChild(spaces());
        }

        private static Place Snap(double x, double y, int column, int row, double scale, bool fineX, bool fineY, Size size)
        {
            Place p = new Place();
            double hair = Hair * Em * scale * size.Height / size.Width;
            // Next to the words in the middle a space moves them by half its width. At the left or right edge it is the whole width, and only one way.
            double n = (Math.Max(First, Math.Min(98, x)) - First) / One, whole = column == 1 || !fineX ? Math.Round(n) : column == 0 ? Math.Floor(n + 1e-6) : Math.Ceiling(n - 1e-6), rest = (n - whole) * One;
            p.X = (int)whole;
            if (fineX) p.Spaces = (int)Math.Round(rest / (column == 1 ? hair / 2 : hair));

            // How far the words move for every size that the invisible letter is bigger.
            double push = Em * (row == 0 ? Above : row == 1 ? (Above - Below) / 2 : -Below), m = (Math.Max(First, Math.Min(98, y)) - First) / One;
            double level = Math.Round(m);
            if (fineY && scale < Biggest - 0.05)
            {
                double under = push > 0 ? Math.Floor(m + 1e-6) : Math.Ceiling(m - 1e-6), need = (m - under) * One / push, most = Biggest - scale;
                // Too far for that: either as far as it goes, or the next whole step, whatever is closer.
                if (need <= most || (need - most) * Math.Abs(push) < Math.Abs(m - level) * One)
                {
                    level = under;
                    double bigger = Math.Round(Math.Min(need, most) / 0.05) * 0.05;
                    if (bigger > 0) p.Big = (int)Math.Round(100 + (scale + bigger - 1) * 400);
                }
            }
            p.Y = (int)level;
            return p;
        }
    }
}
