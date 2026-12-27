using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace YTColorSubtitles
{
    // The people of a video: their names, their voices and their looks.
    public partial class MainWindow
    {
        /// <summary>Everybody the user has a look or a voice for. Speech to text gets these names, so it writes them the right way.</summary>
        internal static List<string> Hints() { return Names.All.Select(n => n.Name).Where(n => !IsUnknown(n)).Concat(MyWords.Names).ToList(); }

        /// <summary>True for the names that the app gives to people it doesn't know, like "Person 2".</summary>
        public static bool IsUnknown(string name) { return MainNames.IsUnknown(name); }

        /// <summary>
        /// Writes down who says each line. A voice that is known from another video has its name, and somebody whose lines had a name
        /// before keeps that. The others are "Person 1" and so on. Returns the name of every number.
        /// </summary>
        internal static Dictionary<int, string> NamePeople(SubDoc doc, List<SubLine> lines, List<int> who, List<HeardPerson> persons)
        {
            Dictionary<int, string> names = new Dictionary<int, string>();
            HashSet<SubLine> mine = new HashSet<SubLine>(lines);
            HashSet<string> taken = new HashSet<string>(doc.Lines.Where(l => !mine.Contains(l)).Select(Names.Of).Where(n => n != null), StringComparer.CurrentCultureIgnoreCase);
            List<int> all = who.Where(w => w >= 0).Distinct().OrderBy(w => w).ToList();
            Func<int, List<SubLine>> of = k => Enumerable.Range(0, lines.Count).Where(i => who[i] == k).Select(i => lines[i]).ToList();
            foreach (int k in all)
            {
                HeardPerson h = persons.ElementAtOrDefault(k);
                if (h != null && h.Name != null && !names.ContainsValue(h.Name)) names[k] = h.Name;
            }
            foreach (int k in all.Where(x => !names.ContainsKey(x)))
            {
                List<SubLine> said = of(k);
                IGrouping<string, string> most = said.Select(Names.Of).Where(n => !IsUnknown(n)).GroupBy(n => n, StringComparer.CurrentCultureIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault();
                if (most != null && most.Count() * 10 >= said.Count * 6 && !names.Values.Any(n => Names.Same(n, most.Key))) names[k] = most.Key;
            }
            int number = 1;
            foreach (int k in all.Where(x => !names.ContainsKey(x)))
            {
                while (taken.Contains("Person " + number)) number++;
                names[k] = "Person " + number++;
            }
            for (int i = 0; i < lines.Count; i++) if (who[i] >= 0) lines[i].Actor = names[who[i]];
            HashSet<string> still = new HashSet<string>(doc.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Actor)).Select(l => l.Actor.Trim()), StringComparer.CurrentCultureIgnoreCase);
            foreach (string gone in doc.People.Keys.Where(n => !still.Contains(n)).ToList()) doc.People.Remove(gone);
            foreach (int k in all) if (persons.ElementAtOrDefault(k) != null) doc.People[names[k]] = persons[k];
            return names;
        }

        /// <summary>Gives every line the look of the person who says it. Returns a sentence about what was found.</summary>
        internal static string PaintPeople(SubDoc doc, List<SubLine> lines, List<int> who, KaraokeMode effect, List<HeardPerson> persons)
        {
            Dictionary<int, string> names = NamePeople(doc, lines, who, persons);
            // People with a look of their own keep it. The others get the colors that are left.
            Dictionary<int, string> looks = names.Where(n => Names.Find(n.Value) != null).ToDictionary(n => n.Key, n => Names.Find(n.Value).Look);
            int next = 0;
            foreach (int k in names.Keys.OrderBy(x => x).Where(x => !looks.ContainsKey(x)).ToList())
            {
                while (next < CrewPreset.People.Length && looks.Values.Contains(CrewPreset.Auto(next).StyleName)) next++;
                looks[k] = CrewPreset.Auto(next++).StyleName;
            }
            List<string> found = new List<string>();
            foreach (IGrouping<int, int> person in Enumerable.Range(0, lines.Count).Where(i => who[i] >= 0).GroupBy(i => who[i]).OrderBy(g => g.Key))
            {
                string look = looks[person.Key];
                CrewPerson color = CrewPreset.People.FirstOrDefault(p => p.StyleName == look);
                Preset preset = color != null ? null : Presets.Mine.Concat(Presets.All).FirstOrDefault(p => p.Name == look);
                if (color == null && preset == null) color = CrewPreset.Auto(person.Key);
                foreach (IGrouping<KaraokeMode, SubLine> same in person.Select(i => lines[i]).GroupBy(l =>
                {
                    KaraokeMode now = RichLine.Parse(l.Text, l.StyleObject, l.Duration).Karaoke;
                    return now != KaraokeMode.None ? now : effect;
                }).ToList())
                {
                    if (color != null) CrewPreset.Apply(doc, same.ToList(), color, same.Key);
                    else Presets.Apply(doc, same.ToList(), preset, same.Key == KaraokeMode.None ? (KaraokeMode?)null : same.Key);
                }
                string name = names[person.Key];
                found.Add((IsUnknown(name) ? color != null ? color.Name : name : name) + " " + person.Count());
            }
            if (found.Count == 0) return "";
            int known = names.Values.Count(n => !IsUnknown(n));
            return (found.Count == 1 ? "I hear one person" + (known == 1 ? ": " + names.Values.First() : "") + "." : "I hear " + found.Count + " people: " + string.Join(", ", found) + ".")
                + (known < found.Count ? " Press Names to say who they are, and I know their voices next time." : " Wrong color? Select a line, hold Shift and click the right one.");
        }

        /// <summary>Plays a part of the video, for example to hear who somebody is.</summary>
        private void PlayPart(double from, double to)
        {
            Pause();
            Seek(from);
            Play(to);
        }

        /// <summary>Gives people the names that the user wrote in the Names window, and remembers how they sound.</summary>
        private void RenamePeople(Dictionary<string, string> names)
        {
            foreach (KeyValuePair<string, string> n in names)
            {
                if (!Names.Same(n.Key, n.Value))
                    foreach (SubLine l in _doc.Lines.Where(l => Names.Same(l.Actor ?? "", n.Key))) l.Actor = n.Value;
                HeardPerson h;
                if (!_doc.People.TryGetValue(n.Key, out h)) continue;
                _doc.People.Remove(n.Key);
                // Two people who turned out to be one: the voice that was heard more stays.
                HeardPerson other;
                if (!_doc.People.TryGetValue(n.Value, out other) || other.Best.Sum(b => b[1] - b[0]) < h.Best.Sum(b => b[1] - b[0])) _doc.People[n.Value] = h;
                if (!IsUnknown(n.Value)) Voices.Learn(n.Value, h.Voice, _mediaPath ?? _fileKey ?? "", _doc.Lines.Where(l => Names.Same(l.Actor ?? "", n.Value)).Sum(l => l.Duration) / 1000.0);
            }
        }
    }
}
