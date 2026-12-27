using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>Shows how colorblind people see the people of a video, and offers colors that everybody can tell apart.</summary>
    public class ColorSightWindow : DarkWindow
    {
        /// <summary>True when the better colors are wanted.</summary>
        public bool Use { get; private set; }

        public ColorSightWindow(List<Speaker> people)
        {
            List<Speaker> mixed = people.Where(p => p.SameAs.Count > 0).Take(12).ToList();
            bool better = mixed.Any(p => p.Better != null);
            // The kind that sees the closest pair the worst.
            ColorSight.Kind kind = mixed.SelectMany(p => p.SameAs.Select(o => new { p, o })).SelectMany(x => new[] { ColorSight.Kind.NoGreen, ColorSight.Kind.NoRed }.Select(k => new { k, far = ColorSight.Apart(ColorSight.See(x.p.Color, k), ColorSight.See(x.o.Color, k)) })).OrderBy(x => x.far).First().k;
            Title = "Colors for everyone";
            Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            StackPanel root = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
            root.Children.Add(new TextBlock { Text = "About 1 in 12 boys and men can't tell some colors apart, most of all red and green. To them, these people look the same:", TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 0, 0, 12) });

            Grid g = new Grid();
            foreach (double w in new[] { 1, 1, 1.0 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
            Action<UIElement, int, int> put = (e, row, column) =>
            {
                while (g.RowDefinitions.Count <= row) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(e, row); Grid.SetColumn(e, column);
                g.Children.Add(e);
            };
            string[] heads = { "What you see", "What they see", better ? "What they see with better colors" : "" };
            for (int i = 0; i < heads.Length; i++)
            {
                TextBlock h = new TextBlock { Text = heads[i], TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 8, 6), FontSize = 12 };
                h.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
                put(h, 0, i);
            }
            int at = 1;
            foreach (Speaker p in mixed)
            {
                put(Chip(p.Title, p.Color), at, 0);
                put(Chip(p.Title, ColorSight.See(p.Color, kind)), at, 1);
                if (better) put(Chip(p.Title, ColorSight.See(p.Better != null ? p.Better.Color : p.Color, kind)), at, 2);
                at++;
            }
            // The black around the words is what YouTube puts there.
            root.Children.Add(new ScrollViewer { Content = g, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });

            List<string> change = mixed.Where(p => p.Better != null).Select(p => p.Title + ": " + Lang.T(p.Better.Name)).ToList();
            TextBlock note = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 12, 0, 0) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            note.Text = better ? Lang.T("The new colors") + ": " + string.Join(", ", change) + ". " + Lang.T("Whoever talks the most keeps their color.") : Lang.T("There are more people here than colors that everybody can tell apart. Their names in front of the subtitles help.");
            root.Children.Add(note);

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            Button use = new Button { Content = "Use the better colors", MinWidth = 96, IsDefault = true, Visibility = better ? Visibility.Visible : Visibility.Collapsed }, close = new Button { Content = better ? "Keep mine" : "OK", MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            use.SetResourceReference(StyleProperty, "Primary");
            use.Click += delegate { Use = true; Close(); };
            close.Click += delegate { Close(); };
            buttons.Children.Add(use);
            buttons.Children.Add(close);
            root.Children.Add(buttons);
            Content = root;
        }

        private static Border Chip(string text, Color c)
        {
            return new Border
            {
                Background = Ui.Brush(Color.FromRgb(8, 8, 8)), CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 5, 10, 6), Margin = new Thickness(0, 0, 8, 6), HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock { Text = text, Foreground = Ui.Brush(c), FontWeight = FontWeights.SemiBold, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis }
            };
        }
    }

    public partial class MainWindow
    {
        /// <summary>Asks about people who look the same to colorblind people. Returns how many of them have another color now.</summary>
        private int CheckSight()
        {
            List<Speaker> people = ColorSight.Check(_doc);
            if (!people.Any(p => p.SameAs.Count > 0)) return 0;
            ColorSightWindow w = new ColorSightWindow(people) { Owner = this };
            w.ShowDialog();
            if (!w.Use) return 0;
            SubLine here = Current;
            _restoring = true;
            int n = UseBetter(_doc, people);
            _restoring = false;
            SortLines();
            Select(here != null && _doc.Lines.Contains(here) ? new[] { here } : _doc.Lines.Take(1));
            Commit(null);
            if (Current != null) ShowLine(Current);
            return n;
        }

        /// <summary>Gives people their better colors. Karaoke, effects and whispers stay, and so do words with a color of their own.</summary>
        internal static int UseBetter(SubDoc doc, List<Speaker> people)
        {
            int n = 0;
            foreach (Speaker p in people.Where(x => x.Better != null))
            {
                List<SubLine> crew = p.Lines.Where(l => CrewPreset.PersonOf(l.StyleObject) != null).ToList(), soft = crew.Where(Maker.IsSoft).ToList();
                foreach (IGrouping<KaraokeMode, SubLine> same in crew.GroupBy(l => RichLine.Parse(l.Text, l.StyleObject, l.Duration).Karaoke).ToList()) CrewPreset.Apply(doc, same.ToList(), p.Better, same.Key);
                foreach (SubLine l in soft) Maker.Soften(l);
                foreach (SubLine l in p.Lines.Except(crew))
                    Rewrite(l, r =>
                    {
                        Unsung(r, p.Color, p.Better.Color);
                        foreach (RunFmt run in r.Runs)
                        {
                            Color old = run.Text ?? l.StyleObject.Primary;
                            if (SameColor(old, p.Color)) run.Text = Color.FromArgb(old.A, p.Better.Color.R, p.Better.Color.G, p.Better.Color.B);
                        }
                    });
                n++;
            }
            return n;
        }
    }
}