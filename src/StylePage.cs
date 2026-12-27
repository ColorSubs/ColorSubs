using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace YTColorSubtitles
{
    // The part of the settings that chooses what the panels are made of.
    public partial class SettingsWindow
    {
        /// <summary>A small picture of each surface, in the colors of now.</summary>
        private void FillStyle(StackPanel p)
        {
            WrapPanel all = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            TextBlock about = Small("");
            about.Margin = new Thickness(0, 6, 0, 0);
            Dictionary<Surface, Border> rings = new Dictionary<Surface, Border>();
            Action show = () =>
            {
                foreach (KeyValuePair<Surface, Border> r in rings)
                {
                    if (r.Key == Surface.Now) r.Value.SetResourceReference(Border.BorderBrushProperty, "Accent"); else r.Value.BorderBrush = Brushes.Transparent;
                    ((Border)r.Value.Child).Child = Picture(r.Key);
                }
                about.Text = Surface.Now.About + ".";
            };
            foreach (Surface surface in Surface.All)
            {
                Surface s = surface;
                Border ring = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), Padding = new Thickness(2), Child = new Border { Width = 112, Height = 62 } };
                StackPanel tile = new StackPanel();
                tile.Children.Add(ring);
                tile.Children.Add(new TextBlock { Text = s.Name, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 2) });
                Button b = new Button { Content = tile, Margin = new Thickness(0, 0, 5, 6), ToolTip = s.About };
                b.SetResourceReference(StyleProperty, "Flat");
                b.Padding = new Thickness(0);
                AutomationProperties.SetName(b, "Style " + s.Name);
                b.Click += delegate { Surface.Now = s; };
                rings[s] = ring;
                all.Children.Add(b);
            }
            p.Children.Add(all);
            p.Children.Add(about);
            Look.Changed += show;
            Closed += delegate { Look.Changed -= show; };
            show();
        }

        /// <summary>A tiny window with a panel, a text and two buttons, made of one surface.</summary>
        private static UIElement Picture(Surface s)
        {
            ResourceDictionary r = s.Sample();
            Func<string, double, CornerRadius> round = (key, k) => new CornerRadius(((CornerRadius)r[key]).TopLeft * k);
            Func<string, Brush> brush = key =>
            {
                // The shine of a big panel would be too high for a small one.
                LinearGradientBrush g = r[key] as LinearGradientBrush;
                if (g == null || g.MappingMode != BrushMappingMode.Absolute) return (Brush)r[key];
                g = g.Clone();
                g.EndPoint = new Point(0, Math.Min(40, g.EndPoint.Y * 0.4));
                return g;
            };
            Grid all = new Grid { ClipToBounds = true };
            all.Children.Add(new Border { Background = Ui.Brush(Look.Background), CornerRadius = new CornerRadius(7) });
            if (s.Light > 0)
                foreach (double[] spot in new[] { new[] { 0.1, 0.1, 0 }, new[] { 0.95, 0.9, 1 } })
                {
                    Color c = spot[2] == 0 ? FancyLook.LightColor : Look.Second(FancyLook.LightColor);
                    RadialGradientBrush light = new RadialGradientBrush { Center = new Point(spot[0], spot[1]), GradientOrigin = new Point(spot[0], spot[1]), RadiusX = 0.75, RadiusY = 1 };
                    light.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Min(255, 150 * s.Light), c.R, c.G, c.B), 0));
                    light.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
                    all.Children.Add(new Border { Background = light, CornerRadius = new CornerRadius(7) });
                }
            StackPanel inside = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 9, 0) };
            inside.Children.Add(new Border { Height = 4, Width = 46, CornerRadius = new CornerRadius(2), Background = Ui.Brush(Ui.Text), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) });
            StackPanel two = new StackPanel { Orientation = Orientation.Horizontal };
            two.Children.Add(new Border { Width = 32, Height = 15, CornerRadius = round("RoundButton", 0.55), Background = Ui.Brush(Look.Accent), Margin = new Thickness(0, 0, 5, 0) });
            two.Children.Add(new Border { Width = 32, Height = 15, CornerRadius = round("RoundButton", 0.55), Background = brush("Button"), BorderBrush = brush("ButtonEdge"), BorderThickness = new Thickness(1) });
            inside.Children.Add(two);
            all.Children.Add(new Border { Margin = new Thickness(9, 8, 9, 8), CornerRadius = round("RoundCard", 0.6), Background = brush("Glass"), BorderBrush = brush("Edge"), BorderThickness = new Thickness(1), Child = inside });
            return all;
        }
    }
}
