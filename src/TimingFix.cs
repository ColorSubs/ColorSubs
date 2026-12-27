using System;
using System.Collections.Generic;
using System.Linq;

namespace YTColorSubtitles
{
    /// <summary>
    /// Finds small problems in the times of subtitles and plans how to repair them: subtitles that overlap, blink away or have tiny gaps between them.
    /// Only subtitles at the same place on the video can be in each other's way. People in different rows may talk at the same time.
    /// </summary>
    public class TimingFix
    {
        /// <summary>A shorter gap than this looks like flicker.</summary>
        public const int TinyGap = 300;
        /// <summary>A subtitle may start this much earlier when there is no room after it.</summary>
        private const int Early = 300;

        public bool Overlaps = true, Short = true, Gaps = true;
        /// <summary>How long a subtitle has to stay, in ms.</summary>
        public int Shortest = 1000;
        /// <summary>The end of the video in ms, or 0 when there is none.</summary>
        public double VideoEnd;

        /// <summary>How many of each problem there are.</summary>
        public int OverlapsFound, ShortFound, GapsFound;
        /// <summary>Subtitles that stay short, because the next one starts right away.</summary>
        public int StillShort;

        private class Item
        {
            public SubLine Line;
            public long Start, End;
            /// <summary>False for lines that weren't chosen, and for the ones that are meant to be on screen together with another one.</summary>
            public bool May;
            public long Length { get { return End - Start; } }
        }

        /// <summary>Where a line is on the video. Lines that move are always alone.</summary>
        private static string PlaceOf(SubLine l)
        {
            RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            if (r.HasMove || Track.Has(l)) return "moves " + l.Index;
            return (r.Align ?? l.StyleObject.Alignment) + (r.PosX == null ? "" : " " + Math.Round(r.PosX.Value) + " " + Math.Round(r.PosY ?? 0));
        }

        /// <summary>
        /// Returns the new start and end of every line that changes. "only" are the lines that may change, or null for all of them.
        /// The lines themselves stay as they are.
        /// </summary>
        public Dictionary<SubLine, long[]> Plan(IEnumerable<SubLine> lines, ICollection<SubLine> only)
        {
            OverlapsFound = ShortFound = GapsFound = StillShort = 0;
            Dictionary<SubLine, long[]> changes = new Dictionary<SubLine, long[]>();
            foreach (IGrouping<string, SubLine> place in lines.Where(l => !l.IsComment && l.End > l.Start && Util.StripTags(l.Text).Trim().Length > 0).GroupBy(PlaceOf))
            {
                List<Item> all = place.OrderBy(l => l.Start).ThenBy(l => l.End).Select(l => new Item { Line = l, Start = l.Start, End = l.End, May = only == null || only.Contains(l) }).ToList();
                // When subtitles are on screen together for most of their time, somebody wanted it that way. A little is a mistake.
                HashSet<Item> together = new HashSet<Item>();
                for (int i = 0; i < all.Count; i++)
                    for (int j = i + 1; j < all.Count && all[j].Start < all[i].End; j++)
                        if (all[j].Start == all[i].Start || (Math.Min(all[i].End, all[j].End) - all[j].Start) * 2 > Math.Min(all[i].Length, all[j].Length)) { together.Add(all[i]); together.Add(all[j]); }
                foreach (Item i in together) i.May = false;
                // Each problem is counted in the file as it is now, and repaired after the ones before it.
                foreach (Item[] p in Pairs(all)) if (IsOverlap(p[0], p[1]) && p[0].May) OverlapsFound++;
                foreach (Item[] p in Pairs(all)) if (IsGap(p[0], p[1]) && p[0].May) GapsFound++;
                ShortFound += all.Count(i => i.May && i.Length < Shortest);

                if (Overlaps) foreach (Item[] p in Pairs(all)) if (IsOverlap(p[0], p[1]) && p[0].May) p[0].End = p[1].Start;
                if (Short) for (int i = 0; i < all.Count; i++) if (all[i].May && all[i].Length < Shortest) Stretch(all, i);
                if (Gaps) foreach (Item[] p in Pairs(all)) if (IsGap(p[0], p[1]) && p[0].May) p[0].End = p[1].Start;
                StillShort += all.Count(i => i.May && i.Length < Shortest);
                foreach (Item i in all) if (i.Start != i.Line.Start || i.End != i.Line.End) changes[i.Line] = new[] { i.Start, i.End };
            }
            return changes;
        }

        private static IEnumerable<Item[]> Pairs(List<Item> all)
        {
            for (int i = 0; i + 1 < all.Count; i++) yield return new[] { all[i], all[i + 1] };
        }

        private static bool IsOverlap(Item a, Item b) { return a.End > b.Start && b.Start > a.Start; }

        private static bool IsGap(Item a, Item b) { return b.Start - a.End > 0 && b.Start - a.End < TinyGap; }

        /// <summary>
        /// Lets a subtitle stay longer until the next one starts. When that isn't enough, it can also come a little earlier.
        /// But only when that makes it long enough, so pressing the button again never moves it further away from the voice.
        /// </summary>
        private void Stretch(List<Item> all, int n)
        {
            Item i = all[n];
            long before = all.Take(n).Select(x => x.End).DefaultIfEmpty(0).Max(), after = n + 1 < all.Count ? all[n + 1].Start : long.MaxValue;
            if (VideoEnd > 0) after = Math.Min(after, (long)VideoEnd / 10 * 10);
            i.End = Math.Max(i.End, Math.Min(i.Start + Shortest, after));
            long start = i.End - Shortest;
            if (start < i.Start && i.Start - start <= Early && start >= before) i.Start = start;
        }
    }
}
