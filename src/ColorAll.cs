using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace YTColorSubtitles
{
    // One picked color for everything that a person says.
    public partial class MainWindow
    {
        // For somebody who has a name (or a number), a color normally goes to everything they say. Without one, only when that is switched on:
        // most subtitles are white, and nobody wants to color all of those by accident.
        private bool _colorPerson, _colorSame;
        private static bool HasPerson(SubLine l) { return !string.IsNullOrWhiteSpace(l.Actor); }
        private bool ColorAll { get { return Current != null && (HasPerson(Current) ? _colorPerson : _colorSame); } }

        /// <summary>The subtitles a color goes to, and how they were before. A color that is dragged around always starts from there.</summary>
        private class ColorGoal
        {
            public List<SubLine> Lines;
            /// <summary>True when they were not all selected: then only the parts with the old color change.</summary>
            public bool All;
            public Color Old;
            public Dictionary<SubLine, string> Before;
        }

        private void WireColorAll()
        {
            _colorPerson = AppSettings.Get("colorall", "1") == "1";
            _colorSame = AppSettings.Get("colorsame", "0") == "1";
            ToggleButton b = Get<ToggleButton>("ColorAllBtn");
            b.Click += delegate
            {
                if (Current == null) return;
                bool on = b.IsChecked == true, person = HasPerson(Current);
                if (person) _colorPerson = on; else _colorSame = on;
                AppSettings.Set(person ? "colorall" : "colorsame", on ? "1" : "0");
                ShowColorAll();
                Status(!on ? "A color now goes only to this subtitle. For some more, hold Ctrl and click them in the list." : person ? "A color now goes to everything " + Current.Actor + " says." : "A color now goes to every subtitle with the same color.");
            };
            // Counting takes a moment in a long file, so it waits until somebody wants to know.
            b.ToolTipOpening += delegate
            {
                if (Current == null) return;
                int n = ColorAll ? SameLines(Current).Count : 0;
                string who = HasPerson(Current) ? " of " + Current.Actor : "";
                b.ToolTip = ColorAll ? "A color goes to " + (n == 1 ? "the 1 subtitle" : "all " + n + " subtitles") + who + " with the color of this one. Click for only this one."
                    : "A color goes only to this subtitle. Click for all subtitles" + who + " with the same color.";
            };
            b.ToolTip = "Where a color goes";
        }

        /// <summary>Shows where a color goes.</summary>
        private void ShowColorAll()
        {
            ToggleButton b = Get<ToggleButton>("ColorAllBtn");
            List<SubLine> lines = Selected;
            bool can = lines.Count > 0 && _rich != null && !_rich.Advanced;
            b.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
            if (!can) return;
            int from, to;
            bool letters = SelectionRange(out from, out to) && to - from < _rich.Plain.Length, many = lines.Count > 1;
            b.IsEnabled = !letters && !many;
            b.IsChecked = ColorAll && b.IsEnabled;
            string text = many ? "These " + lines.Count : letters ? "Selected text" : !ColorAll ? "Only this one" : HasPerson(lines[0]) ? "All of " + lines[0].Actor : "All in this color";
            Get<TextBlock>("ColorAllText").Text = text;
            AutomationProperties.SetName(b, "Colors go to: " + text);
        }

        private readonly Dictionary<SubLine, KeyValuePair<string, Color>> _mainColors = new Dictionary<SubLine, KeyValuePair<string, Color>>();

        /// <summary>The color of the first letters of a subtitle.</summary>
        private Color MainColor(SubLine l)
        {
            if (l.Text.IndexOf('{') < 0) return l.StyleObject.Primary;
            KeyValuePair<string, Color> known;
            string now = l.Style + "|" + l.Text;
            if (_mainColors.TryGetValue(l, out known) && known.Key == now) return known.Value;
            RunFmt first = RichLine.Parse(l.Text, l.StyleObject, l.Duration).Runs.FirstOrDefault(r => r.T.Any(char.IsLetterOrDigit));
            Color c = first == null || first.Text == null ? l.StyleObject.Primary : first.Text.Value;
            if (_mainColors.Count > 20000) _mainColors.Clear();
            _mainColors[l] = new KeyValuePair<string, Color>(now, c);
            return c;
        }

        // How see-through it is doesn't matter: whispers are softer, but it's the same color.
        private static bool SameColor(Color a, Color b) { return a.R == b.R && a.G == b.G && a.B == b.B; }

        private static bool IsSound(SubLine l) { return l.Style == SoundWords.StyleName; }

        /// <summary>
        /// Everything a person says in the color of this line, or without a person every subtitle in that color. A line that got another color
        /// by hand keeps it, and [door slams] doesn't change together with the words.
        /// </summary>
        private List<SubLine> SameLines(SubLine l)
        {
            Color c = MainColor(l);
            string who = (l.Actor ?? "").Trim();
            return _doc.Lines.Where(x => x == l || (!x.IsComment && Names.Same((x.Actor ?? "").Trim(), who) && IsSound(x) == IsSound(l) && SameColor(MainColor(x), c))).ToList();
        }

        private ColorGoal WhereColorGoes()
        {
            ColorGoal g = new ColorGoal { Lines = Selected };
            int a, b;
            if (ColorAll && g.Lines.Count == 1 && (!SelectionRange(out a, out b) || (_rich != null && b - a >= _rich.Plain.Length)))
            {
                g.All = true;
                g.Old = MainColor(g.Lines[0]);
                g.Lines = SameLines(g.Lines[0]);
            }
            g.Before = g.Lines.ToDictionary(l => l, l => l.Text);
            return g;
        }

        /// <summary>Gives the text of all these subtitles a color.</summary>
        private void SetTextColor(Color c, string kind, ColorGoal goal)
        {
            if (!goal.All)
            {
                int a, b;
                bool part = SelectionRange(out a, out b);
                EditLines(kind, (r, st) =>
                {
                    if (!part) Unsung(r, r.Runs.Count > 0 ? r.Runs[0].Text ?? st.Primary : st.Primary, c);
                    foreach (RunFmt run in part ? r.Slice(a, b) : r.Runs) run.Text = c == st.Primary ? (Color?)null : c;
                });
                return;
            }
            EditLines(kind, (r, st) =>
            {
                Unsung(r, goal.Old, c);
                foreach (RunFmt run in r.Runs)
                {
                    Color old = run.Text ?? st.Primary;
                    if (!SameColor(old, goal.Old)) continue;
                    Color n = c.A == 255 ? Color.FromArgb(old.A, c.R, c.G, c.B) : c;
                    run.Text = n == st.Primary ? (Color?)null : n;
                }
            }, goal);
            TellColored(goal);
        }

        /// <summary>The words that aren't sung yet are a dark version of the color, so they change with it. Another color there was picked by hand.</summary>
        private static void Unsung(RichLine r, Color old, Color now)
        {
            if (CrewPreset.IsDarkOf(r.Unsung, old)) r.Unsung = CrewPreset.Dark(now);
        }

        private void TellColored(ColorGoal goal)
        {
            if (!goal.All || goal.Lines.Count < 2) return;
            string who = HasPerson(goal.Lines[0]) ? " of " + goal.Lines[0].Actor : "";
            Status(goal.Lines.Count + " subtitles" + who + " have it now. Only want some? Click \"" + Get<TextBlock>("ColorAllText").Text + "\" next to the colors.");
        }

        /// <summary>Somebody else who has this color for most of what they say, or null.</summary>
        private string OwnerOf(CrewPerson color, string not)
        {
            return _doc.Lines.Where(l => !l.IsComment && HasPerson(l) && !Names.Same(l.Actor, not)).GroupBy(l => l.Actor.Trim(), StringComparer.CurrentCultureIgnoreCase)
                .Select(g => new { g.Key, All = g.Count(), With = g.Count(l => CrewPreset.PersonOf(l.StyleObject) == color) }).Where(g => g.With > 0 && g.With * 2 >= g.All).OrderByDescending(g => g.With).Select(g => g.Key).FirstOrDefault();
        }

        /// <summary>The color for everything a person says. Songs keep their karaoke, and whispers stay soft.</summary>
        private int CrewFor(List<SubLine> lines, CrewPerson who, bool all)
        {
            List<SubLine> soft = lines.Where(Maker.IsSoft).ToList();
            int skipped = 0;
            // Without a person it is the same as clicking the dot for each of them: new ones get the karaoke of the Color Crew look.
            if (!all || !HasPerson(lines[0])) skipped = CrewPreset.Apply(_doc, lines, who, null);
            else
                foreach (IGrouping<KaraokeMode, SubLine> same in lines.GroupBy(l => RichLine.Parse(l.Text, l.StyleObject, l.Duration).Karaoke).ToList())
                    skipped += CrewPreset.Apply(_doc, same.ToList(), who, same.Key);
            foreach (SubLine l in soft) Maker.Soften(l);
            return skipped;
        }
    }
}
